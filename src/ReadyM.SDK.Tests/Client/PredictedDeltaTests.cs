using ReadyM.Api.Multiplayer.Serialization;
using ReadyM.SDK.Client;
using Friflo.Engine.ECS;
using LiteNetLib.Utils;
using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;
using ReadyM.Api.ECS.Registry;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.ECS;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.ECS.Jobs;
using ReadyM.Api.Multiplayer.ECS.Managers;
using ReadyM.Api.Multiplayer.Protocol.Enums;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Archetypes.Core;
using ReadyM.SDK.Client.Entities;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Events;
using ReadyM.SDK.TestHarness;
using ReadyM.SDK.Tests.Client.Fixtures;
using ReadyM.SDK.Client.Mapping;

namespace ReadyM.SDK.Tests.Client;

/// <summary>
/// A guess meeting the server's delta through the job that really applies deltas, on an entity this client
/// owns. The other prediction tests hand the hooks a delta themselves; this is what says the job calls them,
/// and in the order the guess depends on.
/// </summary>
public class PredictedDeltaTests : IDisposable
{
    private static readonly NetworkSerializationContext Context = new(
        new StubInternedStrings(), new FakeNetworkedEntities(), new FailOnErrorLogger(), nameof(PredictedDeltaTests));

    private const RelayMessageCode Code = (RelayMessageCode)ushort.MaxValue;

    private readonly TestContainer _container;

    private readonly ArchetypeRegistry _archetypes;
    private readonly LocalPlayer _player = new();

    public PredictedDeltaTests()
    {
        _container = new TestContainer();
        _container.Init();

        _container.RegisterSingleton<ILoggerFactory>(new LoggerFactory([new FailOnErrorLoggerProvider()]));
        _container.RegisterSingleton<ILogger>(new FailOnErrorLogger());

        var store = new EntityStore();

        // What a game's ArchetypeRegistry holds: every declared shape's archetype, under its full name
        _archetypes = new ArchetypeRegistry(store, new FailOnErrorLogger(), ScannedArchetypes.All(), []);
        _archetypes.SetThread(Thread.CurrentThread);

        _container.RegisterSingleton(store);
        _container.RegisterSingleton(_archetypes);
        _container.RegisterSingleton<IArchetypeNames>(_archetypes);
        _container.RegisterSingleton<IPlayerIdProvider>(_player);
        _container.RegisterSingleton<INetworkedEntityManager, NetworkedEntityManager>();

        // The test assembly's entity handlers, native inits and services, as the client's scan registers them
        GeneratedShapes.RegisterEntityHandlersFixMe(_container, typeof(PredictedDeltaTests).Assembly);
        GeneratedShapes.RegisterServicesFixMe(_container, typeof(PredictedDeltaTests).Assembly);
        _container.RegisterSingleton<EntityHandlerRegistry>();
        _container.RegisterSingleton<ClientEntityLifecycle>();

        _container.RegisterSingleton<PredictionDeltaHooks>();
        _container.RegisterSingleton<GuessedValueRegistry>();
        _container.RegisterSingleton<PredictedRaiseRegistry>();
        _container.RegisterSingleton<ShapeMappingRegistry>();
        _container.RegisterSingleton<ClientEntityApi>();
        _container.RegisterMapping<IEntityApi, ClientEntityApi>();
        _container.RegisterSingleton<IEntities, ClientEntities>();

        _container.StartEntityLifecycle();

        Entities = _container.Resolve<IEntities>();
        Hooks = _container.Resolve<PredictionDeltaHooks>().For<LockdownComponent>();
        PredictedRaises = _container.Resolve<PredictedRaiseRegistry>();
        Job = new ApplyDeltaJob<LockdownComponent>(
            _container.Resolve<INetworkedEntityManager>(), _player, Hooks, Context, new FailOnErrorLogger());
    }

    private IEntities Entities { get; }

    private PredictionDeltaHooks<LockdownComponent> Hooks { get; }

    private PredictedRaiseRegistry PredictedRaises { get; }

    private ApplyDeltaJob<LockdownComponent> Job { get; }

    public void Dispose()
    {
        _container.Dispose();
        _archetypes.Dispose();
    }

    private Settlement Town()
    {
        var town = Entities.Create<Settlement>();

        Component(town).ClearDirty();
        Component(town).ClearApiFlag();

        return town;
    }

    private static ref LockdownComponent Component(Settlement town)
        => ref EntityHandle.Of(town).GetComponent<LockdownComponent>();

    /// <summary>The server's delta for the town, carrying only what it changed, through the real job.</summary>
    private void Arrives(Settlement town, bool? active = null, int? hour = null)
    {
        var server = default(LockdownComponent);

        if (active is { } changedActive)
            server.Active = !changedActive;

        if (hour is { } changedHour)
            server.Hour = changedHour + 1;

        server.ClearDirty();

        if (active is { } carriedActive)
            server.Active = carriedActive;

        if (hour is { } carriedHour)
            server.Hour = carriedHour;

        var writer = new NetDataWriter();
        writer.Put(EntityHandle.Of(town).GetComponent<MetadataComponent>().NetId);
        server.WriteDelta(writer, in Context);

        Job.Execute(new NetDataReader(writer.CopyData()));
    }

    [Fact]
    public void The_town_is_this_clients_own()
        => Assert.Equal(_player.PlayerId, EntityHandle.Of(Town()).GetComponent<MetadataComponent>().Owner);

    [Fact]
    public void A_delta_carrying_the_guessed_value_answers_the_guess()
    {
        var town = Town();

        PredictedRaises.StartRaise(Code, 0).Predicting(() => town.PredictLockdownActive(true));

        Arrives(town, active: true);
        PredictedRaises.RollBackExpired(PredictedRaiseRegistry.Timeout);

        Assert.True(town.LockdownActive);
        Assert.Null(Hooks.AfterDeltaRead);
    }

    /// <summary>
    /// The answer came from the server, so it is not sent back, and the game is told to show it: on an owned
    /// entity that is the mark of a change from the API, which the job puts on whatever the delta carried.
    /// </summary>
    [Fact]
    public void An_answered_guess_leaves_the_servers_value_for_the_game_and_nothing_to_send()
    {
        var town = Town();

        PredictedRaises.StartRaise(Code, 0).Predicting(() => town.PredictLockdownActive(true));
        Component(town).ClearApiFlag();

        Arrives(town, active: true);

        Assert.True(Component(town).ChangedFromApi);
        Assert.False(Component(town).IsDirty);
    }

    [Fact]
    public void A_delta_carrying_another_field_leaves_the_guess_and_the_deadline_puts_the_servers_value_back()
    {
        var town = Town();

        PredictedRaises.StartRaise(Code, 0).Predicting(() => town.PredictLockdownActive(true));

        Arrives(town, hour: 7);

        Assert.True(town.LockdownActive);
        Assert.Equal(7, town.LockdownHour);
        Assert.False(Component(town).IsDirty);

        PredictedRaises.RollBackExpired(PredictedRaiseRegistry.Timeout);

        Assert.False(town.LockdownActive);
        Assert.Equal(7, town.LockdownHour);
    }

    private sealed class LocalPlayer : IPlayerIdProvider
    {
        public PlayerId? PlayerId { get; } = new(7);
    }

    private sealed class TestContainer : DependencyContainerBase;
}
