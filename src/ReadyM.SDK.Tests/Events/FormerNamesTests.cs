using Friflo.Engine.ECS;
using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;
using ReadyM.Api.ECS.Registry;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Helpers;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.Client;
using ReadyM.Api.Multiplayer.ECS;
using ReadyM.Api.Multiplayer.ECS.Managers;
using ReadyM.Api.Multiplayer.Interning;
using ReadyM.Relay.Server.Sdk.Players;
using ReadyM.SDK.Attributes;
using ReadyM.SDK.Client;
using ReadyM.SDK.Client.Events;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Events;
using ReadyM.SDK.Server;
using ReadyM.SDK.Server.Entities;
using ReadyM.SDK.Server.Events;
using ReadyM.SDK.TestHarness;
using ReadyM.SDK.Tests.ExternalMod;

namespace ReadyM.SDK.Tests.Events;

/// <summary>A mod that asks for the raisers by their former names gets the ones the new names give, and raises with them.</summary>
public class FormerNamesTests
{
#pragma warning disable CS0618 // The former names are what is tested
    private sealed class ClientMod(INetworkedEvents shared, IClientNetworkedEvents client)
    {
        public INetworkedEvents Shared { get; } = shared;

        // A mod may pass the client's raiser on as the shared one
        public INetworkedEvents Client { get; } = client;

        public INetworkedEventRaise Chime(Action prediction, Action rollback)
            => client.Raise(new ChimeEvent { Hour = 3 }).Predicting(prediction).Rollback(rollback);
    }

    private sealed class ServerMod(INetworkedEvents shared, IServerNetworkedEvents server)
    {
        public INetworkedEvents Shared { get; } = shared;

        public INetworkedEvents Server { get; } = server;

        public void Chime()
        {
            Shared.Raise(new ChimeEvent { Hour = 1 });
            server.RaiseAs(new PlayerId(5), gameEvent: new ChimeEvent { Hour = 2 });
            server.RaiseIn(DimensionId.Main, new ChimeEvent { Hour = 3 });
        }
    }
#pragma warning restore CS0618

    [Fact]
    public void A_client_mod_raises_by_the_former_names()
    {
        using var archetypes = new ArchetypeRegistry(new EntityStore(), new FailOnErrorLogger(), Array.Empty<IArchetypeRegistration>(), []);
        archetypes.SetThread(Thread.CurrentThread);
        var relay = new FakeRpcClient();
        using var container = Container();
        container.RegisterSingleton<IRpcClient>(relay);
        container.RegisterSingleton(archetypes);
        container.RegisterSdk();
        using var host = new FakeRelay();
        host.RegisterShapes(typeof(FakeRelay).Assembly);
        container.RegisterSingleton<INetworkedEventEntityReader>(new NetworkedEventEntityReader(host.CreateEntityApi(), new FailOnErrorLogger()), replace: true);
        container.RegisterSingleton<PendingActionScheduler<CommandBufferSynced>>(new PendingActionUpdater<CommandBufferSynced>(null!, new FailOnErrorLogger()));
        container.RegisterModDeclarations([typeof(ChimeEvent).Assembly], new FailOnErrorLogger());
        container.RegisterSingleton<ClientMod>();
        var entry = container.Resolve<GameEventRegistry>().Access<ChimeEvent>();
        Assert.NotNull(entry.Contract);
        Assert.Equal(0, relay.Subscriptions);
        container.StartHostedServices();
        Assert.True(relay.Subscriptions > 0);

        var mod = container.Resolve<ClientMod>();
        var predicted = 0;
        mod.Chime(() => predicted++, () => { });
        mod.Shared.Raise(new ChimeEvent { Hour = 4 });

        Assert.Equal(1, predicted);
        Assert.Equal(0, relay.Sent);
        container.Resolve<GameEventCoordinator>().Drain();
        Assert.Equal(2, relay.Sent);
        Assert.Same(container.Resolve<IGameEvents>(), mod.Shared);
        Assert.Same(container.Resolve<IClientGameEvents>(), mod.Client);
    }

    [Fact]
    public void A_server_mod_raises_by_the_former_names()
    {
        using var host = new FakeRelay();
        host.RegisterShapes(typeof(FakeRelay).Assembly);
        var chimes = new Chimes();
        using var container = Container();
        var api = host.CreateEntityApi();
        container.RegisterSingleton<IEntityApi>(api);
        container.RegisterSingleton<IEntities>(new ServerEntities(api));
        // The container owns it, so disposing the container disposes it
        container.RegisterSingleton(new FakeRpcRelay().CreateRpcApi());
        container.RegisterSingleton<IPlayers>(new FakePlayers());
        ServerSdk.Register(container);
        ServerSdk.RegisterModDeclarations(container, [typeof(ChimeEvent).Assembly], new FailOnErrorLogger());
        ServerSdk.RegisterModDeclarations(container, [typeof(ChimeEvent).Assembly], new FailOnErrorLogger());
        container.RegisterSingleton<IGameEventHandlers<ChimeEvent>>(chimes);
        container.RegisterSingleton<ServerMod>();
        container.StartHostedServices();

        var mod = container.Resolve<ServerMod>();
        mod.Chime();
        Assert.Empty(chimes.Heard);
        container.Resolve<GameEventCoordinator>().Drain();

        Assert.Equal([(1, PlayerId.Server), (2, new PlayerId(5)), (3, PlayerId.Server)], chimes.Heard);
        Assert.Same(container.Resolve<IGameEvents>(), mod.Shared);
        Assert.Same(container.Resolve<IServerGameEvents>(), mod.Server);
    }

    private static TestContainer Container()
    {
        var container = new TestContainer();
        container.Init();
        container.RegisterSingleton<ILoggerFactory>(new LoggerFactory([new FailOnErrorLoggerProvider()]));
        container.RegisterSingleton<ILogger>(new FailOnErrorLogger());
        container.RegisterSingleton<IInternedStringIndex>(new StubInternedStrings());
        container.RegisterSingleton<INetworkedEntityManager>(new FakeNetworkedEntities());

        return container;
    }

    private sealed class Chimes : IGameEventHandlers<ChimeEvent>
    {
        public List<(int Hour, PlayerId Origin)> Heard { get; } = [];

        public string Mod => "Listener";

        public IReadOnlyList<string> After => [];

        public void Run(Stage stage, ref ChimeEvent gameEvent, EventContext context)
        {
            if (stage == Stage.Apply)
                Heard.Add((gameEvent.Hour, context.Origin));
        }
    }

    private sealed class TestContainer : DependencyContainerBase;
}
