using System.Runtime.InteropServices;
using LiteNetLib.Utils;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.ConflictResolution;
using ReadyM.Api.Multiplayer.Interop;
using ReadyM.Api.Multiplayer.RPC;
using ReadyM.SDK.Attributes;
using ReadyM.SDK.Events;
using ReadyM.SDK.Server.Entities;
using ReadyM.SDK.Server.Events;
using ReadyM.SDK.TestHarness;
using ReadyM.SDK.Tests.ExternalMod;

namespace ReadyM.SDK.Tests.Server;

public class ModServerEventsBindTests : IDisposable
{
    private readonly FakeRelay _relay = new();
    private readonly ServerEventScopes _scopes;
    private readonly List<ServerEventHandlerDelegate> _subscribed = [];
    private readonly List<ServerEventHandlerDelegate> _unsubscribed = [];

    // Rooted for the test's life: the twin holds only their function pointers
    private readonly SubscribeServerEventsDelegate _subscribe;
    private readonly UnsubscribeServerEventsDelegate _unsubscribe;

    public ModServerEventsBindTests()
    {
        _relay.RegisterShapes(typeof(FakeRelay).Assembly);
        _scopes = new ServerEventScopes(_relay.CreateEntityApi());
        _subscribe = _subscribed.Add;
        _unsubscribe = _unsubscribed.Add;
    }

    public void Dispose() => _relay.Dispose();

    private ModServerEvents Build()
        => new(_relay.CreateEntityApi(), _scopes, new StubNetworkTime(), new StubChangeTracking(), new FailOnErrorLogger());

    private ModServerEvents.NativeBinding Binding => new()
    {
        Subscribe = Marshal.GetFunctionPointerForDelegate(_subscribe),
        Unsubscribe = Marshal.GetFunctionPointerForDelegate(_unsubscribe),
    };

    [Fact]
    public void Building_it_subscribes_nothing()
    {
        using var events = Build();

        Assert.Empty(_subscribed);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void A_queued_refusal_only_goes_to_the_original_connection(bool disconnect, bool reconnect)
    {
        using var events = Build();
        events.Bind(Binding);
        var notify = Assert.Single(_subscribed);
        var player = new PlayerId(3);
        var payload = new ServerEventPayload { Player = player };
        notify(ServerEventKind.PlayerConnected, payload);

        var api = _relay.CreateEntityApi();
        var logger = new FailOnErrorLogger();
        var relay = new FakeRpcRelay();
        using var rpc = relay.CreateRpcApi();
        var queue = new GameEventQueue(logger, RpcSide.Server);
        var contract = new ShoutEventContract();
        var registration = new NetworkedGameEventRegistration<ShoutEvent>(contract, new StubInternedStrings(), new FakeNetworkedEntities(), logger);
        var registry = new GameEventRegistry(queue, [registration]);
        using var transport = new ServerGameEventTransport(registry, rpc, new NetworkedEventEntityReader(api, logger),
            new ServerNetworkedEventPolicy(_scopes), _scopes, new ServerNetworkedEventSender(rpc, new ServerEntities(api), new FakePlayers()));
        var refuser = new Refuser();
        var coordinator = new GameEventCoordinator(queue, [new GameEventHandlerSet<ShoutEvent>([refuser])], [transport]);
        transport.OnScopeStart();
        var body = new NetDataWriter();
        new ShoutEvent().WriteNetwork(body, default);
        relay.Deliver(contract.Code, player, body, DimensionId.Main);
        new ServerGameEvents(registry, api, _scopes).RaiseAs(player, new ShoutEvent());

        if (disconnect)
            notify(ServerEventKind.PlayerDisconnected, payload);
        if (reconnect)
            notify(ServerEventKind.PlayerConnected, payload);
        coordinator.Drain();

        Assert.Equal(2, refuser.Rejected);
        Assert.Empty(relay.Sent);
        if (reconnect)
        {
            relay.Deliver(contract.Code, player, body, DimensionId.Main);
            coordinator.Drain();
            Assert.Equal(player, Assert.Single(relay.Sent).Player);
        }
    }

    private sealed class Refuser : IGameEventHandlers<ShoutEvent>
    {
        public int Rejected { get; private set; }
        public string Mod => nameof(Refuser);
        public IReadOnlyList<string> After => [];

        public void Run(Stage stage, ref ShoutEvent gameEvent, EventContext context)
        {
            if (stage == Stage.Validate)
                context.Cancel();
            if (stage == Stage.Rejected)
                Rejected++;
        }
    }

    [Fact]
    public void Bind_subscribes_once()
    {
        using var events = Build();

        events.Bind(Binding);

        Assert.Single(_subscribed);
        Assert.Throws<InvalidOperationException>(() => events.Bind(Binding));
        Assert.Single(_subscribed);
    }

    [Fact]
    public void Dispose_unsubscribes_what_Bind_subscribed()
    {
        var events = Build();
        events.Bind(Binding);

        events.Dispose();

        Assert.Single(_unsubscribed);
    }

    [Fact]
    public void Dispose_before_Bind_unsubscribes_nothing()
    {
        var events = Build();

        events.Dispose();

        Assert.Empty(_unsubscribed);
    }

    private sealed class StubNetworkTime : INetworkTime
    {
        public uint GetCurrentTime() => 0;
    }
}
