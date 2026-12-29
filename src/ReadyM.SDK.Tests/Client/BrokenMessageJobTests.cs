using System.Numerics;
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
using ReadyM.Api.Multiplayer.Interop;
using ReadyM.Api.Multiplayer.Serialization;
using ReadyM.Native.Container;
using ReadyM.Native.LowLevel;
using ReadyM.SDK.TestHarness;
using ReadyM.SDK.Tests.Client.Fixtures;

namespace ReadyM.SDK.Tests.Client;

/// <summary>What the jobs that apply snapshots and deltas do with a message that ends early, or names something unknown.</summary>
public sealed class BrokenMessageJobTests : IDisposable
{
    private static readonly PlayerId Owner = new(7);
    private static readonly NetworkId First = new(Owner, 1);
    private static readonly NetworkId Second = new(Owner, 2);
    private static readonly NetworkId Target = new(Owner, 3);
    private static readonly NetworkId Unknown = new(Owner, 300);

    // Nothing here is any of these
    private static readonly PlayerId UnknownPlayer = new(4000);
    private static readonly AreaId UnknownArea = new("nobody is here");
    private static readonly CellId UnknownCell = new("nor here");
    private static readonly DimensionId UnknownDimension = new(77);

    private readonly EntityStore _world = new();
    private readonly ArchetypeRegistry _archetypes;
    private readonly NetworkedEntityManager _manager;
    private readonly ErrorRecordingLogger _log = new();
    private readonly PredictionDeltaHooks<ManyFieldsComponent> _hooks = new PredictionDeltaHooks().For<ManyFieldsComponent>();
    private readonly NetworkSerializationContext _context;
    private readonly Entity _first;
    private readonly Entity _second;
    private readonly Entity _target;

    public BrokenMessageJobTests()
    {
        _archetypes = new ArchetypeRegistry(_world, new FailOnErrorLogger(), Array.Empty<IArchetypeRegistration>(), []);
        _archetypes.SetThread(Thread.CurrentThread);
        _manager = new NetworkedEntityManager(_archetypes, _world, new LocalPlayer(), new FailOnErrorLogger());
        _context = new NetworkSerializationContext(new StubInternedStrings(), _manager, _log, nameof(ManyFieldsComponent));
        _first = _world.CreateEntity(new MetadataComponent(First, default, Owner), Filled(1, default));
        _second = _world.CreateEntity(new MetadataComponent(Second, default, Owner), Filled(2, default));
        _target = _world.CreateEntity(new MetadataComponent(Target, default, Owner));
    }

    public void Dispose()
    {
        _manager.Dispose();
        _archetypes.Dispose();
    }

    private static ManyFieldsComponent Filled(int number, RawEntity target)
    {
        var hits = new NativeList<int>(2, AllocatorKind.Default);
        hits.Add(number);
        hits.Add(number * 10);
        var component = new ManyFieldsComponent
        {
            Count = number,
            Target = target,
            Name = $"name {number}",
            Position = new Vector3(number, number + 1, number + 2),
            Label = new NativeString64($"label {number}", true),
            Player = UnknownPlayer,
            Area = UnknownArea,
            Cell = UnknownCell,
            Dimension = UnknownDimension,
            FullArea = new FullAreaId(UnknownDimension, UnknownArea),
            FullCell = new FullCellId(UnknownDimension, UnknownArea, UnknownCell),
        };
        component.SetHits(hits);
        hits.Dispose();
        return component;
    }

    // As another end writes it: the first entity gets 11 and the second 12, both naming the target
    private static byte[] Message(bool delta, NetworkId target, NetworkId first)
    {
        var entities = new FakeNetworkedEntities();
        var theirs = RawEntities.From(77, 3);
        entities.Add(target, theirs);
        var context = new NetworkSerializationContext(new StubInternedStrings(), entities, new FailOnErrorLogger(), "sender");

        var writer = new NetDataWriter();
        if (!delta)
            writer.Put(2u);

        foreach (var (id, number) in new[] { (first, 11), (Second, 12) })
        {
            var component = Filled(number, theirs);
            writer.Put(id);
            if (delta)
                component.WriteDelta(writer, in context);
            else
                component.WriteNetwork(writer, in context);
            component.Dispose();
        }

        return writer.CopyData();
    }

    private void Apply(bool delta, byte[] message)
    {
        var reader = new NetDataReader(message);
        if (delta)
            new ApplyDeltaJob<ManyFieldsComponent>(_manager, new LocalPlayer(), _hooks, _context, _log).Execute(reader);
        else
            new ApplySnapshotJob<ManyFieldsComponent>(_manager, _context).Execute(reader);

        // Whoever reads on finds the end of the message
        Assert.True(reader.EndOfData);
    }

    private static void AssertHolds(Entity entity, int number, RawEntity target)
    {
        ref var component = ref entity.GetComponent<ManyFieldsComponent>();
        Assert.Equal(number, component.Count);
        Assert.Equal(target, component.Target);
        Assert.Equal($"name {number}", component.Name);
        Assert.Equal(new Vector3(number, number + 1, number + 2), component.Position);
        Assert.Equal($"label {number}", component.Label.ToString());
        Assert.Equal((2, number, number * 10), (component.HitsCount, component.GetHits(0), component.GetHits(1)));
        Assert.Equal(UnknownPlayer, component.Player);
        Assert.Equal(UnknownArea, component.Area);
        Assert.Equal(UnknownCell, component.Cell);
        Assert.Equal(UnknownDimension, component.Dimension);
        Assert.Equal(new FullAreaId(UnknownDimension, UnknownArea), component.FullArea);
        Assert.Equal(new FullCellId(UnknownDimension, UnknownArea, UnknownCell), component.FullCell);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_whole_message_is_applied_and_ids_of_nothing_here_arrive_as_sent(bool delta)
    {
        Apply(delta, Message(delta, Target, First));

        AssertHolds(_first, 11, _target.RawEntity);
        AssertHolds(_second, 12, _target.RawEntity);
        Assert.Empty(_log.Errors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_missing_entity_leaves_the_fields_beside_it_and_the_entities_after_it(bool delta)
    {
        Apply(delta, Message(delta, Unknown, First));

        AssertHolds(_first, 11, default);
        AssertHolds(_second, 12, default);
        Assert.Equal(2, _log.Errors.Count);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void A_message_cut_anywhere_applies_whole_components_or_nothing_of_them(bool delta, bool firstIsUnknown)
    {
        var message = Message(delta, Target, firstIsUnknown ? Unknown : First);
        for (var length = 0; length < message.Length; length++)
        {
            Reset();
            Apply(delta, message[..length]);

            var firstArrived = _first.GetComponent<ManyFieldsComponent>().Count == 11;
            AssertHolds(_first, firstArrived ? 11 : 1, firstArrived ? _target.RawEntity : default);
            AssertHolds(_second, 2, default);
        }

        Assert.All(_log.Errors, error => Assert.Contains(nameof(ManyFieldsComponent), error));
        Assert.NotEmpty(_log.Errors);
    }

    [Fact]
    public void A_snapshot_cut_anywhere_adds_no_half_read_component()
    {
        var message = Message(delta: false, Target, First);
        for (var length = 0; length < message.Length; length++)
        {
            Reset();
            _second.RemoveComponent<ManyFieldsComponent>();
            Apply(delta: false, message[..length]);

            Assert.False(_second.HasComponent<ManyFieldsComponent>());
            _second.AddComponent(Filled(2, default));
        }
    }

    [Fact]
    public void What_was_put_aside_for_a_delta_is_put_back_when_the_delta_is_broken()
    {
        var (before, after) = (0, 0);
        _hooks.BeforeDeltaRead += (int _, ref ManyFieldsComponent _) => before++;
        _hooks.AfterDeltaRead += (int _, ref ManyFieldsComponent _) => after++;
        var message = Message(delta: true, Target, First);

        for (var length = 0; length < message.Length; length++)
            Apply(delta: true, message[..length]);

        Assert.True(before > 0);
        Assert.Equal(before, after);
    }

    private void Reset()
    {
        foreach (var (entity, number) in new[] { (_first, 1), (_second, 2) })
        {
            var filled = Filled(number, default);
            entity.GetComponent<ManyFieldsComponent>().Assign(filled);
            filled.Dispose();
        }
    }

    private sealed class LocalPlayer : IPlayerIdProvider
    {
        public PlayerId? PlayerId { get; } = Owner;
    }
}
