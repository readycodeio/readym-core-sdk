using Friflo.Engine.ECS;
using LiteNetLib.Utils;
using ReadyM.Api.ECS.Registry;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.ECS;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.ECS.Jobs;
using ReadyM.Api.Multiplayer.ECS.Managers;
using ReadyM.Api.Multiplayer.ECS.Values;
using ReadyM.Api.Multiplayer.Extensions;
using ReadyM.Api.Multiplayer.Interop;
using ReadyM.Api.Multiplayer.Serialization;
using ReadyM.SDK.TestHarness;
using ReadyM.SDK.Tests.Client.Fixtures;

namespace ReadyM.SDK.Tests.Client;

/// <summary>A component that stores an entity, applied by the jobs that apply snapshots and deltas.</summary>
public sealed class StoredEntityJobTests : IDisposable
{
    private static readonly PlayerId Owner = new(7);
    private static readonly NetworkId Holder = new(Owner, 1);
    private static readonly NetworkId Target = new(Owner, 2);
    private static readonly NetworkId Unknown = new(Owner, 9);

    private readonly EntityStore _world = new();
    private readonly ArchetypeRegistry _archetypes;
    private readonly NetworkedEntityManager _manager;
    private readonly ErrorRecordingLogger _log = new();
    private readonly NetworkSerializationContext _context;
    private readonly Entity _holder;
    private readonly Entity _target;

    public StoredEntityJobTests()
    {
        _archetypes = new ArchetypeRegistry(_world, new FailOnErrorLogger(), Array.Empty<IArchetypeRegistration>(), []);
        _archetypes.SetThread(Thread.CurrentThread);
        _manager = new NetworkedEntityManager(_archetypes, _world, new LocalPlayer(), new FailOnErrorLogger());
        _context = new NetworkSerializationContext(new StubInternedStrings(), _manager, _log, nameof(StoredEntityComponent));
        _holder = _world.CreateEntity(new MetadataComponent(Holder, default, Owner), new StoredEntityComponent());
        _target = _world.CreateEntity(new MetadataComponent(Target, default, Owner));
    }

    public void Dispose()
    {
        _manager.Dispose();
        _archetypes.Dispose();
    }

    private RawEntity Stored => _holder.GetComponent<StoredEntityComponent>().Target;

    // As the sender writes it, whose own entity for the target is another one
    private void Apply(bool delta, NetworkId holder, NetworkId target, PlayerId? sender = null)
    {
        var entities = new FakeNetworkedEntities();
        var theirs = RawEntities.From(77, 3);
        entities.Add(target, theirs);
        var context = new NetworkSerializationContext(new StubInternedStrings(), entities, new FailOnErrorLogger(), "sender");
        var component = new StoredEntityComponent { Target = theirs };

        var writer = new NetDataWriter();
        if (!delta)
            writer.Put(1u);

        writer.Put(holder);
        if (delta)
            component.WriteDelta(writer, in context);
        else
            component.WriteNetwork(writer, in context);

        var reader = new NetDataReader(writer.CopyData());
        if (delta)
        {
            var job = new ApplyDeltaJob<StoredEntityComponent>(
                _manager, new LocalPlayer(), new PredictionDeltaHooks().For<StoredEntityComponent>(), _context, _log);
            using (sender is { } player ? DeltaApplyContext.WithAuthoritativeSender(player) : default)
                job.Execute(reader);
        }
        else
        {
            new ApplySnapshotJob<StoredEntityComponent>(_manager, _context).Execute(reader);
        }

        Assert.True(reader.EndOfData);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_receiver_stores_its_own_entity(bool delta)
    {
        Apply(delta, Holder, Target);

        Assert.Equal(_target.RawEntity, Stored);
        Assert.Empty(_log.Errors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_missing_entity_is_one_error_and_none_is_stored(bool delta)
    {
        _holder.GetComponent<StoredEntityComponent>().Target = _target.RawEntity;

        Apply(delta, Holder, Unknown);

        Assert.Equal(default, Stored);
        var error = Assert.Single(_log.Errors);
        Assert.Contains(nameof(StoredEntityComponent), error);
        Assert.Contains(Unknown.ToString(), error);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_component_of_an_unknown_entity_is_read_past_without_an_error(bool delta)
    {
        Apply(delta, Unknown, new NetworkId(Owner, 10));

        Assert.Empty(_log.Errors);
    }

    [Fact]
    public void A_delta_from_a_player_who_does_not_own_the_entity_is_read_past_without_an_error()
    {
        Apply(delta: true, Holder, Unknown, sender: new PlayerId(8));

        Assert.Equal(default, Stored);
        Assert.Empty(_log.Errors);
    }

    private sealed class LocalPlayer : IPlayerIdProvider
    {
        public PlayerId? PlayerId { get; } = Owner;
    }
}
