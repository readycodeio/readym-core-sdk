using System.Numerics;
using LiteNetLib.Utils;
using Microsoft.Extensions.Logging;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.ECS;
using ReadyM.Api.Multiplayer.RPC;
using ReadyM.Api.Multiplayer.ECS.Managers;
using ReadyM.Api.Multiplayer.ECS.Values;
using ReadyM.Api.Multiplayer.Interop;
using ReadyM.Api.Multiplayer.Serialization;
using ReadyM.Relay.Server.Sdk.Rpc;
using ReadyM.SDK.Attributes;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Events;
using ReadyM.SDK.Server.Entities;
using ReadyM.SDK.Server.Events;
using ReadyM.SDK.TestHarness;
using ReadyM.SDK.Tests.ExternalMod;
using ReadyM.SDK.Tests.Rpc;

namespace ReadyM.SDK.Tests.Events;

/// <summary>An event that cannot be read never reaches a handler, and the log says so once.</summary>
public sealed class BrokenEventTests : IDisposable
{
    private static readonly PlayerId Somebody = new(5);

    // What precedes an event on a client: the kind, and the origin
    private const int HeaderLength = 2;

    private readonly SharedWorld _world = new();
    private readonly FakeRelay _relay = new();
    private readonly FakeRpcRelay _toServer = new();
    private readonly FakeRpcClient _toClient = new();
    private readonly RpcApi _rpc;
    private readonly Recorder _onServer = new();
    private readonly Recorder _onClient = new();
    private readonly ServerGameEventTransport _server;
    private readonly GameEventCoordinator _serverEvents;
    private readonly ClientGameEventTransport _client;
    private readonly DeliveryEventContract _contract = new();
    private readonly NetworkSerializationContext _context;
    private readonly DeliveryEvent _event;

    public BrokenEventTests()
    {
        _relay.RegisterShapes(typeof(FakeRelay).Assembly);
        _rpc = _toServer.CreateRpcApi(_world.Log);
        var api = _relay.CreateEntityApi();
        var scopes = new ServerEventScopes(api);
        scopes.PlayerConnected(Somebody);
        var entities = new NetworkedEventEntityReader(_world.Api, _world.Log);

        var registration = new NetworkedGameEventRegistration<DeliveryEvent>(_contract, new StubInternedStrings(), _world.Networked, _world.Log);
        var server = new GameEventQueue(_world.Log, RpcSide.Server);
        _server = new ServerGameEventTransport(new GameEventRegistry(server, [registration]), _rpc, entities,
            new ServerNetworkedEventPolicy(scopes), scopes, new ServerNetworkedEventSender(_rpc, new ServerEntities(api), new FakePlayers()));
        _serverEvents = new GameEventCoordinator(server, [new GameEventHandlerSet<DeliveryEvent>([_onServer])], [_server]);
        _server.OnScopeStart();

        var client = new GameEventQueue(_world.Log, RpcSide.Client);
        _client = new ClientGameEventTransport(new GameEventRegistry(client, [registration]), _toClient, entities,
            new PredictedRaiseRegistry(new GuessedValueRegistry(new PredictionDeltaHooks(), _world.Log), _world.Log), _world.Ecs);
        _world.AddEvents(new GameEventCoordinator(client, [new GameEventHandlerSet<DeliveryEvent>([_onClient])], [_client]));
        _client.OnScopeStart();

        _context = new NetworkSerializationContext(new StubInternedStrings(), _world.Networked, _world.Log, nameof(BrokenEventTests));
        _event = new DeliveryEvent
        {
            Number = 3,
            At = new Vector3(1, 2, 3),
            To = new Address { Player = Somebody, Area = new AreaId("an area"), Cell = new CellId("a cell"), Dimension = new DimensionId(4) },
            By = _world.Entities.Create<Courier>(),
            Note = "a note",
        };
    }

    public void Dispose()
    {
        _client.Dispose();
        _server.Dispose();
        _rpc.Dispose();
        _relay.Dispose();
        _world.Dispose();
    }

    private byte[] Message(bool onServer, bool refused = false, DeliveryReject? reason = null)
    {
        var writer = new NetDataWriter();
        if (!onServer)
            new NetworkedEventHeader(refused, Somebody).Write(writer);

        _event.WriteNetwork(writer, in _context);
        if (refused)
        {
            writer.Put("a mod");
            _contract.WriteReason(writer, in _context, reason);
        }

        return writer.CopyData();
    }

    private void Deliver(bool onServer, byte[] bytes)
    {
        if (onServer)
        {
            var body = new NetDataWriter();
            body.Put(bytes);
            _toServer.Deliver(_contract.Code, Somebody, body, DimensionId.Main);
            _serverEvents.Drain();
            return;
        }

        var message = ReceivedMessage.Of(bytes);
        // On another thread, as the network's is, so it waits for the tick
        var network = new Thread(() => _toClient.Deliver(_contract.Code, message));
        network.Start();
        network.Join();
        _world.Tick();
        Assert.True(message.IsNull, "the message was not given back");
    }

    private Recorder Handlers(bool onServer) => onServer ? _onServer : _onClient;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_whole_event_runs_its_handlers(bool onServer)
    {
        Deliver(onServer, Message(onServer));

        Assert.Contains(Stage.Apply, Handlers(onServer).Ran.Select(ran => ran.Stage));
        Assert.All(Handlers(onServer).Ran, ran => Assert.Equal((3, new Vector3(1, 2, 3), "a note"), (ran.Event.Number, ran.Event.At, ran.Event.Note)));
        Assert.Empty(_world.Log.Entries);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_event_cut_anywhere_runs_no_handler_and_is_logged_once(bool onServer)
    {
        var message = Message(onServer);
        var logged = new HashSet<string>();
        for (var length = onServer ? 0 : HeaderLength; length < message.Length; length++)
        {
            _world.Log.Entries.Clear();
            Deliver(onServer, message[..length]);

            var entry = Assert.Single(_world.Log.Entries);
            Assert.Equal(LogLevel.Error, entry.Level);
            logged.Add(entry.Message);
        }

        Assert.Empty(Handlers(onServer).Ran);
        foreach (var member in new[] { nameof(DeliveryEvent.At), nameof(DeliveryEvent.To) })
            Assert.Contains($"Dropped {nameof(DeliveryEvent)}: the message is cut short or broken at its {member}", logged);
    }

    /// <summary>Nothing says which event it would have been about.</summary>
    [Fact]
    public void A_message_too_short_for_its_header_is_ignored()
    {
        for (var length = 0; length < HeaderLength; length++)
            Deliver(onServer: false, Message(onServer: false)[..length]);

        Assert.Empty(_onClient.Ran);
        Assert.Empty(_world.Log.Entries);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_event_that_names_an_entity_that_is_not_here_is_one_warning(bool onServer)
    {
        var message = Message(onServer);
        _world.Entities.Delete(_event.By);

        Deliver(onServer, message);

        Assert.Empty(Handlers(onServer).Ran);
        var entry = Assert.Single(_world.Log.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Contains($"{nameof(DeliveryEvent)}: its {nameof(DeliveryEvent.By)} names", entry.Message);
    }

    [Fact]
    public void A_failed_refusal_send_is_logged_and_the_server_still_runs_rejected()
    {
        _onServer.Refuse = true;
        var body = new NetDataWriter();
        _event.WriteNetwork(body, in _context);
        _toServer.Deliver(_contract.Code, Somebody, body, DimensionId.Main);
        _world.Entities.Delete(_event.By);

        _serverEvents.Drain();

        Assert.Empty(_toServer.Sent);
        var error = Assert.Single(_world.Log.Entries);
        Assert.Equal(LogLevel.Error, error.Level);
        Assert.Contains(nameof(DeliveryEvent), error.Message);
        Assert.Equal([Stage.Validate, Stage.Rejected], _onServer.Ran.Select(entry => entry.Stage));
    }

    [Fact]
    public void A_refusal_arrives_with_its_reason()
    {
        Deliver(onServer: false, Message(onServer: false, refused: true, new DeliveryReject { Code = 7, Text = "closed" }));

        var refused = Assert.Single(_onClient.Ran);
        Assert.Equal(Stage.Rejected, refused.Stage);
        var reason = Assert.IsType<DeliveryReject>(refused.Reason);
        Assert.Equal((7, "closed"), (reason.Code, reason.Text));
        Assert.Empty(_world.Log.Entries);
    }

    [Fact]
    public void A_refusal_cut_inside_its_reason_arrives_without_one_and_is_logged_once()
    {
        var whole = Message(onServer: false, refused: true, new DeliveryReject { Code = 7, Text = "closed" });
        var reasonStart = Message(onServer: false, refused: true).Length;
        for (var length = reasonStart; length < whole.Length; length++)
        {
            _world.Log.Entries.Clear();
            _onClient.Ran.Clear();
            Deliver(onServer: false, whole[..length]);

            var refused = Assert.Single(_onClient.Ran);
            Assert.Equal((Stage.Rejected, null), (refused.Stage, refused.Reason));
            Assert.Equal(
                (LogLevel.Error, $"{nameof(DeliveryEvent)} was refused, but the message is cut short or broken at the reason"),
                Assert.Single(_world.Log.Entries));
        }
    }

    private sealed class Recorder : IGameEventHandlers<DeliveryEvent>
    {
        public List<(Stage Stage, DeliveryEvent Event, object? Reason)> Ran { get; } = [];

        public string Mod => nameof(BrokenEventTests);

        public IReadOnlyList<string> After => [];

        public bool Refuse { get; set; }

        public void Run(Stage stage, ref DeliveryEvent e, EventContext context)
        {
            Ran.Add((stage, e, context.Cancellation.Reason));
            if (Refuse && stage == Stage.Validate)
                context.Cancel();
        }
    }
}
