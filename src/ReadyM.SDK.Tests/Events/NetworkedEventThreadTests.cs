using Friflo.Engine.ECS;
using LiteNetLib.Utils;
using ReadyM.Api.Multiplayer.ECS;
using ReadyM.Api.DI;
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

    private readonly TestContainer _server = new();

    // Answers the entity api's lookups for the thread that built it
    private readonly FakeRelay _host = new();

    private readonly RpcApi _rpc = new FakeRpcRelay().CreateRpcApi();

    private readonly List<string> _ran = [];
    private readonly GameEventQueue _events = new(new FailOnErrorLogger());

    public NetworkedEventThreadTests()
    {
        // The test's own thread stands in for the ECS thread, the way a host marks its own before ticking
        _archetypes.SetThread(Thread.CurrentThread);

        // A server mod asks the host through its entity api, which the fake relay answers for the thread that built it
        // No shape is created here, so the harness's own assembly, which declares none, is enough
        _host.RegisterShapes(typeof(FakeRelay).Assembly);
        var api = _host.CreateEntityApi();
        var scopes = new ServerEventScopes(api);

        _server.Init();
        _server.RegisterSingleton<IEntityApi>(api);
        _server.RegisterSingleton(new ServerNetworkedEventCoordinator<PingEvent>(
            new PingEventContract(),
            [new Handlers(_ran)],
            _rpc,
            new NetworkedEventEntityReader(api, new FailOnErrorLogger()),
            new ServerNetworkedEventPolicy(scopes),
            scopes,
            new ServerNetworkedEventSender(_rpc, new ServerEntities(api), new FakePlayers()),
            new StubInternedStrings(),
            new FakeNetworkedEntities(),
            new FailOnErrorLogger(), _events));
    }

    public void Dispose()
    {
        _server.Dispose();
        _rpc.Dispose();
        _host.Dispose();
        _archetypes.Dispose();
    }

    private IGameEvents Client()
    {
        var logger = new FailOnErrorLogger();
        var predictions = new PredictedRaiseRegistry(new GuessedValueRegistry(new PredictionDeltaHooks(), logger), logger);
        var coordinator = new ClientNetworkedEventCoordinator<PingEvent>(
            new PingEventContract(), [], _relay, new NetworkedEventEntityReader(_server.Resolve<IEntityApi>(), logger),
            predictions, new StubInternedStrings(), new FakeNetworkedEntities(), logger, new PendingActionUpdater<CommandBufferSynced>(null!, logger), _events);
        return new ClientGameEvents(Routes(coordinator), _archetypes);
    }

    private static GameEventRoutes Routes(params IGameEventCoordinator[] coordinators)
    {
        var routes = new GameEventRoutes();
        routes.Bind(coordinators);
        return routes;
    }

    private IServerGameEvents Server()
        => new ServerGameEvents(Routes(_server.Resolve<ServerNetworkedEventCoordinator<PingEvent>>()), _server.Resolve<IEntityApi>());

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
        Client().Raise(new PingEvent());

        Assert.Equal(0, _relay.Sent);
        _events.Drain();
        Assert.Equal(1, _relay.Sent);
    }

    [Fact]
    public void A_client_raise_off_the_ECS_thread_is_refused_and_nothing_is_sent()
    {
        var thrown = Elsewhere(() => Client().Raise(new PingEvent()));

        AssertRefused(thrown);
        Assert.Equal(0, _relay.Sent);
    }

    [Fact]
    public void A_server_raise_on_the_ECS_thread_runs_the_event()
    {
        Server().Raise(new PingEvent());

        Assert.Empty(_ran);
        _events.Drain();
        Assert.Equal(["Apply"], _ran);
    }

    [Fact]
    public void A_server_raise_off_the_ECS_thread_is_refused_and_nothing_runs()
    {
        var thrown = Elsewhere(() => Server().Raise(new PingEvent()));

        AssertRefused(thrown);
        Assert.Empty(_ran);
    }

    [Fact]
    public void Raising_as_another_player_off_the_ECS_thread_is_refused_the_same_way()
    {
        var thrown = Elsewhere(() => Server().RaiseAs(new PlayerId(3), new PingEvent()));

        AssertRefused(thrown);
        Assert.Empty(_ran);
    }

    [Fact]
    public void A_server_raise_of_an_event_no_assembly_declares_throws_naming_it()
    {
        var events = new ServerGameEvents(Routes(), _server.Resolve<IEntityApi>());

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

    private sealed class TestContainer : DependencyContainerBase;
}
