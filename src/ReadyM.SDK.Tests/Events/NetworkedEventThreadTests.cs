using Friflo.Engine.ECS;
using LiteNetLib.Utils;
using ReadyM.Api.Multiplayer.ECS;
using ReadyM.Api.Multiplayer.RPC;
using ReadyM.Api.ECS.Registry;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Helpers;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.Client;
using ReadyM.Api.Multiplayer.Protocol;
using ReadyM.Api.Multiplayer.Protocol.Enums;
using ReadyM.Api.Multiplayer.Serialization;
using ReadyM.Relay.Server.Sdk.Rpc;
using ReadyM.SDK.Attributes;
using ReadyM.SDK.Client.Events;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Events;
using ReadyM.SDK.Server.Entities;
using ReadyM.SDK.Server.Events;
using ReadyM.SDK.TestHarness;
using Xunit;

namespace ReadyM.SDK.Tests.Events;

/// <summary>
/// A raise belongs on the ECS thread, where the entities it names and the guesses made at them live. Raised from
/// anywhere else it races them, and the way that showed up was a guess whose deadline was sometimes lost. So a
/// raise off the thread is refused on the spot, saying where it should have been made instead.
/// </summary>
public class NetworkedEventThreadTests : IDisposable
{
    private readonly ArchetypeRegistry _archetypes = new(new EntityStore(), new FailOnErrorLogger(), Array.Empty<IArchetypeRegistration>(), []);

    private readonly FakeRpcClient _relay = new();

    // Answers the entity api's lookups for the thread that built it
    private readonly FakeRelay _host = new();

    private readonly RpcApi _rpc = new FakeRpcRelay().CreateRpcApi();

    private readonly List<string> _ran = [];
    private readonly GameEventCoordinator _serverEvents;
    private readonly GameEventCoordinator _clientEvents;
    private readonly ClientGameEvents _client;
    private readonly ServerGameEvents _server;

    public NetworkedEventThreadTests()
    {
        // The test's own thread stands in for the ECS thread, the way a host marks its own before ticking
        _archetypes.SetThread(Thread.CurrentThread);

        // A server mod asks the host through its entity api, which the fake relay answers for the thread that built it
        // No shape is created here, so the harness's own assembly, which declares none, is enough
        _host.RegisterShapes(typeof(FakeRelay).Assembly);
        var api = _host.CreateEntityApi();
        var scopes = new ServerEventScopes(api);

        var logger = new FailOnErrorLogger();
        var reader = new NetworkedEventEntityReader(api, logger);
        var registration = new NetworkedGameEventRegistration<PingEvent>(new PingEventContract(), new StubInternedStrings(),
            new FakeNetworkedEntities(), logger);
        var serverQueue = new GameEventQueue(logger, RpcSide.Server);
        var serverRegistry = new GameEventRegistry(serverQueue, [registration]);
        _server = new ServerGameEvents(serverRegistry, api, scopes);
        _serverEvents = new GameEventCoordinator(serverQueue, [new GameEventHandlerSet<PingEvent>([new Handlers(_ran)])],
            [new ServerGameEventTransport(serverRegistry, _rpc, reader, new ServerNetworkedEventPolicy(scopes), scopes,
                new ServerNetworkedEventSender(_rpc, new ServerEntities(api), new FakePlayers()))]);

        var predictions = new PredictedRaiseRegistry(new GuessedValueRegistry(new PredictionDeltaHooks(), logger), logger);
        var clientQueue = new GameEventQueue(logger, RpcSide.Client);
        var clientRegistry = new GameEventRegistry(clientQueue, [registration]);
        _client = new ClientGameEvents(clientRegistry, _archetypes, _relay, predictions);
        _clientEvents = new GameEventCoordinator(clientQueue, [new GameEventHandlerSet<PingEvent>([])],
            [new ClientGameEventTransport(clientRegistry, _relay, reader, predictions, new PendingActionUpdater<CommandBufferSynced>(null!, logger))]);
    }

    public void Dispose()
    {
        _rpc.Dispose();
        _host.Dispose();
        _archetypes.Dispose();
    }

    /// <summary>Runs the call on a thread of its own and hands back what it threw, as a callback from the game would.</summary>
    private static Exception? Elsewhere(Action raise)
    {
        Exception? thrown = null;
        var thread = new Thread(() =>
        {
            try
            {
                raise();
            }
            catch (Exception exception)
            {
                thrown = exception;
            }
        }) { Name = "Game callback" };

        thread.Start();
        thread.Join();

        return thrown;
    }

    [Fact]
    public void A_client_raise_on_the_ECS_thread_goes_to_the_server()
    {
        _client.Raise(new PingEvent());

        Assert.Equal(0, _relay.Sent);
        _clientEvents.Drain();
        Assert.Equal(1, _relay.Sent);
    }

    [Fact]
    public void A_client_raise_off_the_ECS_thread_is_refused_and_nothing_is_sent()
    {
        var thrown = Elsewhere(() => _client.Raise(new PingEvent()));

        AssertRefused(thrown);
        _clientEvents.Drain();
        Assert.Equal(0, _relay.Sent);
    }

    [Fact]
    public void A_server_raise_on_the_ECS_thread_runs_the_event()
    {
        _server.Raise(new PingEvent());

        Assert.Empty(_ran);
        _serverEvents.Drain();
        Assert.Equal(["Apply"], _ran);
    }

    [Fact]
    public void A_server_raise_off_the_ECS_thread_is_refused_and_nothing_runs()
    {
        var thrown = Elsewhere(() => _server.Raise(new PingEvent()));

        AssertRefused(thrown);
        _serverEvents.Drain();
        Assert.Empty(_ran);
    }

    [Fact]
    public void Raising_as_another_player_off_the_ECS_thread_is_refused_the_same_way()
    {
        var thrown = Elsewhere(() => _server.RaiseAs(new PlayerId(3), new PingEvent()));

        AssertRefused(thrown);
        _serverEvents.Drain();
        Assert.Empty(_ran);
    }

    [Fact]
    public void A_server_raise_of_an_event_no_assembly_declares_throws_naming_it()
    {
        var api = _host.CreateEntityApi();
        var registry = new GameEventRegistry(new GameEventQueue(new FailOnErrorLogger(), RpcSide.Server), []);
        var events = new ServerGameEvents(registry, api, new ServerEventScopes(api));

        var thrown = Assert.Throws<InvalidOperationException>(() => events.Raise(new PingEvent()));

        Assert.Contains("PingEvent", thrown.Message);
        Assert.Empty(_ran);
    }

    /// <summary>It names the event and the thread it came from, and says what to do about it.</summary>
    private static void AssertRefused(Exception? thrown)
    {
        var refused = Assert.IsType<EventRaisedOffEcsThreadException>(thrown);

        Assert.Contains("PingEvent", refused.Message);
        Assert.Contains("Game callback", refused.Message);
        Assert.Contains("ECS thread", refused.Message);
        Assert.Contains("Schedule", refused.Message);
    }

    private struct PingEvent : INetworkedEvent
    {
        public RelayMessageCode Code => (RelayMessageCode)ushort.MaxValue;

        public void WriteNetwork(NetDataWriter writer, in NetworkSerializationContext context)
        {
        }
    }

    private sealed class PingEventContract : INetworkedEventContract<PingEvent>
    {
        public RelayMessageCode Code => (RelayMessageCode)ushort.MaxValue;

        public EventScope Scope => EventScope.Server;

        public Replication Replication => Replication.Anyone;

        public EntityHandle? Subject(in PingEvent networkEvent) => null;

        public bool TryArea(in PingEvent networkEvent, out FullAreaId area)
        {
            area = default;
            return false;
        }

        public bool TryCell(in PingEvent networkEvent, out FullCellId cell)
        {
            cell = default;
            return false;
        }

        public PlayerId Target(in PingEvent networkEvent) => PlayerId.Invalid;

        public bool TryRead(INetworkedEventEntityReader entities, NetDataReader reader, in NetworkSerializationContext context, out PingEvent networkEvent)
        {
            networkEvent = default;
            return true;
        }

        public void WriteReason(NetDataWriter writer, in NetworkSerializationContext context, object? reason)
        {
        }

        public object? ReadReason(NetDataReader reader, in NetworkSerializationContext context) => null;
    }

    private sealed class Handlers(List<string> ran) : IGameEventHandlers<PingEvent>
    {
        public string Mod => "Pinger";

        public IReadOnlyList<string> After => [];

        public void Run(Stage stage, ref PingEvent networkEvent, EventContext context)
        {
            if (stage == Stage.Apply)
                ran.Add("Apply");
        }
    }

}
