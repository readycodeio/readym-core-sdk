using LiteNetLib;
using LiteNetLib.Utils;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.Client;
using ReadyM.Api.Multiplayer.ECS;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.ECS.Values;
using ReadyM.Api.Multiplayer.RPC;
using ReadyM.Api.Multiplayer.Serialization;
using ReadyM.SDK.Client.Events;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Events;
using ReadyM.SDK.TestHarness;
using ReadyM.SDK.Tests.ExternalMod;
using ReadyM.SDK.Tests.Rpc;

namespace ReadyM.SDK.Tests.Events;

/// <summary>An event keeps raw entities and values, and gives back and sends what was put in it.</summary>
public sealed class EventDataTests : IDisposable
{
    private readonly SharedWorld _world = new();
    private readonly HandoverEventContract _contract = new();
    private readonly NetworkedEventEntityReader _entities;
    private readonly NetworkSerializationContext _context;
    private readonly Courier _from;
    private readonly Courier _to;

    private ClientGameEvents Client(FakeRpcClient relay)
    {
        var logger = new FailOnErrorLogger();
        var queue = new GameEventQueue(logger, RpcSide.Client);
        var registration = new NetworkedGameEventRegistration<HandoverEvent>(
            _contract, new StubInternedStrings(), _world.Networked, logger);
        var registry = new GameEventRegistry(queue, [registration]);
        var predictions = new PredictedRaiseRegistry(new GuessedValueRegistry(new PredictionDeltaHooks(), logger), logger);
        var transport = new ClientGameEventTransport(registry, relay, _entities, predictions, _world.Ecs);
        _world.AddEvents(new GameEventCoordinator(queue, [], [transport]));
        return new ClientGameEvents(registry, _world.Archetypes, relay, predictions);
    }

    [Fact]
    public void A_client_raise_missing_a_required_entity_fails_before_prediction()
    {
        var relay = new FakeRpcClient();
        var client = Client(relay);
        var predicted = false;

        var error = Assert.Throws<InvalidOperationException>(() =>
            client.Raise(new HandoverEvent()).Predicting(() => predicted = true));

        Assert.Contains("'From' is a Courier with no live networked entity", error.Message);
        Assert.False(predicted);
        _world.Tick();
        Assert.Empty(relay.Messages);
    }

    [Fact]
    public void A_client_sends_the_entity_it_raised_even_if_prediction_deletes_it()
    {
        var relay = new FakeRpcClient();
        var client = Client(relay);
        var handover = new HandoverEvent { From = _from, Count = 5 };
        var expected = RelayMessage.ToServer(_contract.Code, DeliveryMethod.ReliableOrdered);
        handover.WriteNetwork(expected.Writer, in _context);

        client.Raise(handover).Predicting(() => _world.Entities.Delete(_from));

        Assert.False(_from.IsValid);
        Assert.Empty(relay.Messages);
        _world.Tick();
        Assert.Equal(expected.Writer.CopyData(), Assert.Single(relay.Messages).Writer.CopyData());
    }

    public EventDataTests()
    {
        _entities = new NetworkedEventEntityReader(_world.Api, _world.Log);
        _context = new NetworkSerializationContext(new StubInternedStrings(), _world.Networked, _world.Log, nameof(EventDataTests));
        _from = _world.Entities.Create<Courier>();
        _to = _world.Entities.Create<Courier>();
    }

    public void Dispose() => _world.Dispose();

    [Fact]
    public void Its_members_read_back_as_they_were_written()
    {
        var handover = new HandoverEvent { From = _from, To = _to, Signed = true, Count = 3 };

        Assert.Equal(EntityHandle.Of(_from), EntityHandle.Of(handover.From));
        Assert.Equal(EntityHandle.Of(_to), EntityHandle.Of(Assert.NotNull(handover.To)));
        Assert.Equal((true, 3), (handover.Signed, handover.Count));

        handover.To = null;
        handover.Signed = false;

        Assert.Null(handover.To);
        Assert.False(handover.Signed);
        Assert.Equal(EntityHandle.Of(_from), EntityHandle.Of(handover.From));
    }

    [Fact]
    public void An_event_nobody_filled_holds_no_entities()
    {
        Assert.False(default(HandoverEvent).From.IsValid);
        Assert.Null(default(HandoverEvent).To);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void It_is_sent_as_its_members_in_the_order_they_are_declared(bool named)
    {
        var expected = new NetDataWriter();
        expected.Put((byte)1);
        NetworkIdOf(_from).Serialize(expected);
        expected.Put((byte)(named ? 1 : 0));
        if (named)
            NetworkIdOf(_to).Serialize(expected);
        expected.Put(true);
        expected.Put(3);

        var bytes = Sent(new HandoverEvent { From = _from, To = named ? _to : null, Signed = true, Count = 3 });

        Assert.Equal(expected.CopyData(), bytes);
        Assert.True(_contract.TryRead(_entities, new NetDataReader(bytes), in _context, out var read));
        Assert.Equal(EntityHandle.Of(_from), EntityHandle.Of(read.From));
        Assert.Equal(named, read.To.HasValue);
        Assert.Equal((true, 3), (read.Signed, read.Count));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_event_of_the_former_attribute_sends_the_same_from_plain_properties(bool named)
    {
        var writer = new NetDataWriter();
        new FormerHandoverEvent { From = _from, To = named ? _to : null, Signed = true, Count = 3 }.WriteNetwork(writer, in _context);
        var bytes = writer.CopyData();

        Assert.Equal(Sent(new HandoverEvent { From = _from, To = named ? _to : null, Signed = true, Count = 3 }), bytes);
        Assert.True(new FormerHandoverEventContract().TryRead(_entities, new NetDataReader(bytes), in _context, out var read));
        Assert.Equal(EntityHandle.Of(_from), EntityHandle.Of(read.From));
        Assert.Equal(named, read.To.HasValue);
        Assert.Equal((true, 3), (read.Signed, read.Count));
    }

    /// <summary>The data has one value for no entity, so an optional member cannot tell a shape without one from null.</summary>
    [Fact]
    public void An_optional_shape_without_an_entity_is_sent_as_null()
        => Assert.Equal(Sent(new HandoverEvent { From = _from }), Sent(new HandoverEvent { From = _from, To = default(Courier) }));

    /// <summary>A plain property keeps the shape itself, which is there and has no entity to name.</summary>
    [Fact]
    public void An_optional_shape_without_an_entity_in_a_plain_property_is_not_sent()
        => Assert.Contains(
            "'To' is a Courier with no live networked entity",
            Assert.Throws<InvalidOperationException>(() => new FormerHandoverEvent { From = _from, To = default(Courier) }
                .WriteNetwork(new NetDataWriter(), in _context)).Message);

    [Fact]
    public void An_event_without_a_live_entity_for_a_required_member_is_not_sent()
    {
        AssertNotSent(new HandoverEvent { To = _to }, "From");

        var gone = new HandoverEvent { From = _from, To = _to };
        _world.Entities.Delete(_to);

        AssertNotSent(gone, "To");
    }

    [Fact]
    public void Writing_sending_and_reading_one_allocates_nothing()
    {
        var writer = new NetDataWriter();
        var reader = new NetDataReader();
        RoundTrip(writer, reader);

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++)
            RoundTrip(writer, reader);

        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
    }

    private void RoundTrip(NetDataWriter writer, NetDataReader reader)
    {
        writer.Reset();
        new HandoverEvent { From = _from, To = _to, Signed = true, Count = 3 }.WriteNetwork(writer, in _context);
        reader.SetSource(writer.Data, 0, writer.Length);
        if (!_contract.TryRead(_entities, reader, in _context, out var read) || !read.From.IsValid || read.To is null || !read.Signed)
            throw new InvalidOperationException("The event did not come back whole.");
    }

    private byte[] Sent(HandoverEvent handover)
    {
        var writer = new NetDataWriter();
        handover.WriteNetwork(writer, in _context);
        return writer.CopyData();
    }

    private void AssertNotSent(HandoverEvent handover, string member)
        => Assert.Contains($"'{member}' is a Courier with no live networked entity", Assert.Throws<InvalidOperationException>(() => Sent(handover)).Message);

    private static NetworkId NetworkIdOf(Courier courier) => EntityHandle.Of(courier).GetComponent<MetadataComponent>().NetId;
}
