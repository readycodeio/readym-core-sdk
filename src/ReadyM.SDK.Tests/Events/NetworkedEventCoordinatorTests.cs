using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Friflo.Engine.ECS;
using LiteNetLib.Utils;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Helpers;
using ReadyM.Api.Multiplayer.RPC;
using ReadyM.Api.Multiplayer.ECS;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.Client;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.ECS.Values;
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
/// One event, several mods. The coordinator is the thing that makes that work: it runs a stage across every
/// mod before the next stage starts, so a second mod's Validate can still refuse what the first one accepted,
/// and it checks the policy and fans out once however many mods are listening.
/// </summary>
public class NetworkedEventCoordinatorTests : IDisposable
{
    private const RelayMessageCode Wire = (RelayMessageCode)ushort.MaxValue;

    private static readonly PlayerId Me = new(2);

    private static readonly PlayerId Somebody = new(5);

    private readonly List<string> _ran = [];
    private GameEventCoordinator _events = null!;
    private GameEventRegistry _registry = null!;
    private IGameEventTransport _transport = null!;

    /// <summary>The scheduler of the ECS thread, which is the test's: what the test hands it itself runs at once.</summary>
    private readonly PendingActionUpdater<CommandBufferSynced> _ecs = new(null!, new FailOnErrorLogger());

    /// <summary>What a mod's generated handler set is, as the coordinator sees it.</summary>
    private sealed class Handlers(string name, List<string> ran, params string[] after)
        : IGameEventHandlers<BlowEvent>
    {
        /// <summary>The stage this one refuses in, and the reason it gives.</summary>
        public (Stage Stage, object? Reason)? Refuses { get; init; }

        /// <summary>What this mod's Filter adds to the damage, so a rewrite can be seen downstream.</summary>
        public int Adds { get; init; }

        /// <summary>What each Apply was told about whether this machine is the client that raised the event.</summary>
        public List<bool> AppliedOnRaisingClient { get; } = [];

        /// <summary>The thread each stage ran on.</summary>
        public List<Thread> RanOn { get; } = [];

        /// <summary>The dimension each stage ran in.</summary>
        public List<DimensionId> RanIn { get; } = [];

        public EventContext Rejection { get; private set; }

        public string Mod => name;

        public IReadOnlyList<string> After => after;

        public void Run(Stage stage, ref BlowEvent e, EventContext ctx)
        {
            ran.Add($"{name}:{stage}:{e.Damage}");
            RanOn.Add(Thread.CurrentThread);
            RanIn.Add(ctx.EventDimension);

            if (stage == Stage.Apply)
                AppliedOnRaisingClient.Add(ctx.IsRaisingClient);

            if (stage == Stage.Rejected)
                Rejection = ctx;

            if (stage == Stage.Filter)
                e.Damage += Adds;

            if (Refuses is { } refusal && refusal.Stage == stage)
                ctx.Cancellation.Cancel(refusal.Reason);
        }
    }

    private struct BlowEvent : INetworkedEvent
    {
        public int Damage { get; set; }

        public RelayMessageCode Code => Wire;

        public void WriteNetwork(NetDataWriter writer, in NetworkSerializationContext context) => writer.Put(Damage);
    }

    /// <summary>Stands in for what the Common project generates beside the event struct.</summary>
    private sealed class Contract(EventScope scope, Replication replication, EntityHandle? subject = null)
        : INetworkedEventContract<BlowEvent>
    {
        public RelayMessageCode Code => Wire;

        public EventScope Scope => scope;

        public Replication Replication => replication;

        public EntityHandle? Subject(in BlowEvent e) => subject;

        public bool TryArea(in BlowEvent e, out FullAreaId area)
        {
            area = default;
            return false;
        }

        public bool TryCell(in BlowEvent e, out FullCellId cell)
        {
            cell = default;
            return false;
        }

        public PlayerId Target(in BlowEvent e) => PlayerId.Invalid;

        public bool TryRead(INetworkedEventEntityReader entities, NetDataReader reader, in NetworkSerializationContext context, out BlowEvent e)
        {
            e = new BlowEvent { Damage = reader.GetInt() };

            return true;
        }

        public void WriteReason(NetDataWriter writer, in NetworkSerializationContext context, object? reason) => writer.Put((int)(reason ?? 0));

        public object? ReadReason(NetDataReader reader, in NetworkSerializationContext context) => reader.GetInt();
    }

    private readonly FakeRelay _world = new();

    // No shape is created here, so the harness's own assembly, which declares none, is enough
    public NetworkedEventCoordinatorTests()
    {
        _world.RegisterIndexed<MetadataComponent, NetworkId>();
        _world.RegisterShapes(typeof(FakeRelay).Assembly);
        _ecs.SetThread(Thread.CurrentThread);
    }

    private readonly FakeRpcRelay _rpc = new();

    // Every RpcApi a test built, disposed with the test
    private readonly List<RpcApi> _rpcApis = [];

    public void Dispose()
    {
        _transport?.Dispose();
        foreach (var rpc in _rpcApis)
            rpc.Dispose();

        _world.Dispose();
    }

    private INetworkedEventEntityReader Reader()
        => new NetworkedEventEntityReader(_world.CreateEntityApi(), new FailOnErrorLogger());

    /// <summary>A server-scoped event, so nothing is sent but refusals.</summary>
    private ServerGameEvents OnServer(Replication replication, params Handlers[] mods)
        => OnServer(new Contract(EventScope.Server, replication), mods);

    private ServerGameEvents OnServer(Contract contract, params Handlers[] mods)
    {
        var api = _world.CreateEntityApi();
        var rpc = _rpc.CreateRpcApi();
        _rpcApis.Add(rpc);
        var scopes = new ServerEventScopes(api);
        scopes.PlayerConnected(Me);
        scopes.PlayerConnected(Somebody);

        var logger = new FailOnErrorLogger();
        var queue = new GameEventQueue(logger, RpcSide.Server);
        _registry = new GameEventRegistry(queue, [new NetworkedGameEventRegistration<BlowEvent>(
            contract, new StubInternedStrings(), new FakeNetworkedEntities(), logger)]);
        _transport = new ServerGameEventTransport(_registry, rpc, Reader(), new ServerNetworkedEventPolicy(scopes),
            scopes, new ServerNetworkedEventSender(rpc, new ServerEntities(api), new FakePlayers()));
        _events = new GameEventCoordinator(queue, [new GameEventHandlerSet<BlowEvent>(mods)], [_transport]);
        return new ServerGameEvents(_registry, api, scopes);
    }

    private ServerGameEvents OnServer(params Handlers[] mods) => OnServer(Replication.Anyone, mods);

    private (ClientGameEventTransport Transport, FakeRpcClient Relay) OnClient(
        PredictedRaiseRegistry predictions, params Handlers[] mods)
    {
        var relay = new FakeRpcClient();
        var logger = new FailOnErrorLogger();
        var queue = new GameEventQueue(logger, RpcSide.Client);
        _registry = new GameEventRegistry(queue, [
            new NetworkedGameEventRegistration<BlowEvent>(new Contract(EventScope.Global, Replication.Anyone),
                new StubInternedStrings(), new FakeNetworkedEntities(), logger),
            new LocalGameEventRegistration<EchoEvent>()]);
        var transport = new ClientGameEventTransport(_registry, relay, Reader(), predictions, _ecs);
        _transport = transport;
        _events = new GameEventCoordinator(queue, [new GameEventHandlerSet<BlowEvent>(mods),
            new GameEventHandlerSet<EchoEvent>([new EchoObserver(relay, _ran)])], [transport]);
        transport.OnScopeStart();
        return (transport, relay);
    }

    private (ClientGameEventTransport Transport, FakeRpcClient Relay) OnClient(params Handlers[] mods)
        => OnClient(new PredictedRaiseRegistry(new GuessedValueRegistry(new PredictionDeltaHooks(), new FailOnErrorLogger()), new FailOnErrorLogger()), mods);

    /// <summary>What the server sends: the header, then the event.</summary>
    private static NetDataWriter Arriving(bool refused, PlayerId origin, int damage, params object[] refusal)
    {
        var message = new NetDataWriter();
        new NetworkedEventHeader(refused, origin).Write(message);
        message.Put(damage);

        foreach (var part in refusal)
        {
            if (part is string mod)
                message.Put(mod);
            else
                message.Put((int)part);
        }

        return message;
    }

    // -- only the two stages before the effect may refuse ----------------------------------------------

    /// <summary>
    /// Apply is the effect, and refusing there would tell the origin "refused" about something already done. It
    /// used to be ignored without a word, which is worse: the handler believed it had stopped the event.
    /// </summary>
    [Theory]
    [InlineData(Stage.Apply)]
    [InlineData(Stage.Observe)]
    public void Refusing_after_the_event_has_been_accepted_says_so(Stage stage)
    {
        var late = new Handlers("Late", _ran) { Refuses = (stage, null) };

        OnServer(late);
        var thrown = Assert.Throws<InvalidOperationException>(() => _events.Dispatch(_registry.Access<BlowEvent>(), default,
            new EventContext(PlayerId.Server, false, new EventCancellation(), DimensionId.Main)));

        Assert.Contains($"Stage.{stage}", thrown.Message);
        Assert.Contains("Validate", thrown.Message);
    }

    /// <summary>Rejected runs because the event was refused already, so refusing it again means nothing.</summary>
    [Fact]
    public void Refusing_in_rejected_says_so()
    {
        var refuser = new Handlers("Refuser", _ran) { Refuses = (Stage.Validate, null) };
        var late = new Handlers("Late", _ran) { Refuses = (Stage.Rejected, null) };

        OnServer(refuser, late);
        var thrown = Assert.Throws<InvalidOperationException>(() => _events.Dispatch(_registry.Access<BlowEvent>(), default,
            new EventContext(PlayerId.Server, false, new EventCancellation(), DimensionId.Main)));

        Assert.Contains("Stage.Rejected", thrown.Message);
    }

    /// <summary>The policy's own refusal comes before any stage, and is not a handler refusing late.</summary>
    [Fact]
    public void A_refusal_before_any_stage_is_still_allowed()
    {
        var refuser = new Handlers("Refuser", _ran) { Refuses = (Stage.Filter, null) };

        OnServer(refuser).RaiseAs(PlayerId.Server, new BlowEvent());
        _events.Drain();

        Assert.Contains("Refuser:Rejected:0", _ran);
        Assert.DoesNotContain("Refuser:Apply:0", _ran);
    }

    // -- one stage at a time, across every mod ---------------------------------------------------------

    /// <summary>
    /// The whole point of the coordinator. Run mod by mod instead and a second mod's Validate would be asked
    /// after the first mod had already applied the event, which is a rule checked too late to mean anything.
    /// </summary>
    [Fact]
    public void A_stage_runs_across_every_mod_before_the_next_stage_starts()
    {
        OnServer(new Handlers("A", _ran), new Handlers("B", _ran)).RaiseAs(PlayerId.Server, new BlowEvent());
        _events.Drain();

        Assert.Equal(
            [
                "A:Validate:0", "B:Validate:0",
                "A:Filter:0", "B:Filter:0",
                "A:Apply:0", "B:Apply:0",
                "A:Observe:0", "B:Observe:0",
            ],
            _ran);
    }

    [Fact]
    public void Local_handlers_and_replicated_sends_and_receives_share_one_client_queue()
    {
        var logger = new FailOnErrorLogger();
        using var archetypes = new ArchetypeRegistry(new EntityStore(), logger, [], []);
        archetypes.SetThread(Thread.CurrentThread);
        var predictions = new PredictedRaiseRegistry(new GuessedValueRegistry(new PredictionDeltaHooks(), logger), logger);
        var (_, relay) = OnClient(predictions, new Handlers("A", _ran));
        var events = new ClientGameEvents(_registry, archetypes, relay, predictions);
        events.Raise(new EchoEvent { Count = 1 });
        events.Raise(new BlowEvent());
        relay.Deliver(Wire, Arriving(false, Somebody, 3));
        events.Raise(new EchoEvent { Count = 2 });

        Assert.Empty(_ran);
        Assert.Equal(0, relay.Sent);
        _events.Drain();
        Assert.Equal(["Echo 1 after 0 sends", "A:Apply:3", "A:Observe:3", "Echo 2 after 1 sends"], _ran);
    }

    private sealed class EchoObserver(FakeRpcClient relay, List<string> ran) : IGameEventHandlers<EchoEvent>
    {
        public string Mod => "Echo";
        public IReadOnlyList<string> After => [];

        public void Run(Stage stage, ref EchoEvent echo, EventContext context)
        {
            if (stage == Stage.Observe)
                ran.Add($"Echo {echo.Count} after {relay.Sent} sends");
        }
    }

    /// <summary>A client runs the two stages that reach it, and neither of the two that never leave the server.</summary>
    [Fact]
    public void A_client_runs_apply_and_observe_across_every_mod_and_nothing_else()
    {
        var (_, relay) = OnClient(new Handlers("A", _ran), new Handlers("B", _ran));

        relay.Deliver(Wire, Arriving(false, Somebody, 3));
        _events.Drain();

        Assert.Equal(["A:Apply:3", "B:Apply:3", "A:Observe:3", "B:Observe:3"], _ran);
    }

    /// <summary>What SkipOnRaisingClient reads, so an Apply the raising client already did does not happen twice.</summary>
    [Fact]
    public void An_event_this_client_raised_comes_back_marked_as_raised_here()
    {
        var mod = new Handlers("A", _ran);
        var (_, relay) = OnClient(mod);
        relay.PlayerId = Me;

        relay.Deliver(Wire, Arriving(false, Me, 3));
        relay.Deliver(Wire, Arriving(false, Somebody, 3));
        _events.Drain();

        Assert.Equal([true, false], mod.AppliedOnRaisingClient);
    }

    /// <summary>The server is no client, so nothing it applies is skipped, whoever raised the event.</summary>
    [Fact]
    public void Nothing_the_server_applies_is_marked_as_raised_on_a_client()
    {
        var mod = new Handlers("A", _ran);
        var server = OnServer(mod);

        server.RaiseAs(PlayerId.Server, new BlowEvent());
        server.RaiseAs(Somebody, new BlowEvent());
        _events.Drain();

        Assert.Equal([false, false], mod.AppliedOnRaisingClient);
    }

    /// <summary>A filter's rewrite is what every later stage, in every mod, is given.</summary>
    [Fact]
    public void What_one_mods_filter_rewrote_is_what_the_next_mod_applies()
    {
        OnServer(new Handlers("A", _ran) { Adds = 5 }, new Handlers("B", _ran) { Adds = 2 })
            .RaiseAs(PlayerId.Server, new BlowEvent());
        _events.Drain();

        Assert.Equal(["A:Apply:7", "B:Apply:7"], _ran.Where(step => step.Contains(":Apply:")));
    }

    // -- refusing --------------------------------------------------------------------------------------

    /// <summary>
    /// An anti-cheat mod's whole job: refuse what the event's own mod was happy with. That only works if its
    /// Validate runs before the owner's Apply, which is what a per-mod ladder cannot do.
    /// </summary>
    [Fact]
    public void A_second_mods_validate_stops_the_first_mods_apply()
    {
        OnServer(
                new Handlers("Owner", _ran),
                new Handlers("Rules", _ran) { Refuses = (Stage.Validate, 9) })
            .RaiseAs(PlayerId.Server, new BlowEvent());
        _events.Drain();

        Assert.Equal(["Owner:Validate:0", "Rules:Validate:0", "Owner:Rejected:0", "Rules:Rejected:0"], _ran);
    }

    /// <summary>Every mod hears that it was refused, not only the one whose handler refused it.</summary>
    [Fact]
    public void A_refusal_reaches_every_mods_rejected_handlers()
    {
        OnServer(new Handlers("A", _ran) { Refuses = (Stage.Validate, 1) }, new Handlers("B", _ran))
            .RaiseAs(PlayerId.Server, new BlowEvent());
        _events.Drain();

        Assert.Equal(["A:Validate:0", "A:Rejected:0", "B:Rejected:0"], _ran);
    }

    [Fact]
    public void A_refusal_in_filter_still_stops_apply()
    {
        OnServer(new Handlers("A", _ran) { Refuses = (Stage.Filter, 1) }, new Handlers("B", _ran))
            .RaiseAs(PlayerId.Server, new BlowEvent());
        _events.Drain();

        Assert.DoesNotContain(_ran, step => step.Contains(":Apply:"));
        Assert.Contains("B:Validate:0", _ran);
    }

    /// <summary>A client is told which mod refused it, so a Rejected handler can say so.</summary>
    [Fact]
    public void A_client_told_of_a_refusal_runs_rejected_alone_and_knows_who_refused()
    {
        var mods = new[] { new Handlers("A", _ran), new Handlers("B", _ran) };
        var (_, relay) = OnClient(mods);

        var message = Arriving(true, Me, 4, "AntiCheat", 7);
        relay.Deliver(Wire, message);
        Array.Clear(message.Data);
        Assert.Empty(_ran);
        _events.Drain();

        Assert.Equal(["A:Rejected:4", "B:Rejected:4"], _ran);
        Assert.All(mods, mod =>
        {
            Assert.Equal(Me, mod.Rejection.Origin);
            Assert.Equal("AntiCheat", mod.Rejection.CancelledBy);
            Assert.Equal(7, mod.Rejection.CancellationReason);
        });
    }

    // -- the policy ------------------------------------------------------------------------------------

    private void ReceiveFromPlayer(params Handlers[] mods)
    {
        OnServer(Replication.ServerAuthoritative, mods);
        _transport.OnScopeStart();
        var body = new NetDataWriter();
        body.Put(0);
        _rpc.Deliver(Wire, Somebody, body, DimensionId.Main);
        _events.Drain();
    }

    [Fact]
    public void The_owner_at_receipt_can_raise_and_the_future_owner_cannot()
    {
        var entity = _world.Create(typeof(MetadataComponent));
        _world.Set(entity, new MetadataComponent { Owner = Somebody });
        var subject = new EntityHandle(entity, _world.CreateEntityApi());
        var mod = new Handlers("A", _ran);
        OnServer(new Contract(EventScope.Server, Replication.OwnershipBased, subject), mod);
        _transport.OnScopeStart();
        var body = new NetDataWriter();
        body.Put(1);
        _rpc.Deliver(Wire, Somebody, body, DimensionId.Main);
        body.Reset();
        body.Put(2);
        _rpc.Deliver(Wire, Me, body, DimensionId.Main);

        _world.Set(entity, new MetadataComponent { Owner = Me });
        Assert.Empty(_ran);
        Assert.Empty(_rpc.Sent);
        _events.Drain();
        Assert.Equal(["A:Validate:1", "A:Filter:1", "A:Apply:1", "A:Observe:1", "A:Rejected:2"], _ran);
        Assert.Equal("policy", mod.Rejection.CancelledBy);
        Assert.Equal(Me, Assert.Single(_rpc.Sent).Player);
    }

    [Fact]
    public void A_message_is_copied_before_return_and_dispatched_with_its_sender_and_dimension_later()
    {
        var mod = new Handlers("A", _ran);
        OnServer(Replication.ServerAuthoritative, mod);
        _transport.OnScopeStart();
        var body = new NetDataWriter();
        body.Put(4);
        _rpc.Deliver(Wire, Somebody, body, new DimensionId(2));
        body.Reset();
        body.Put(99);

        Assert.Empty(_ran);
        Assert.Empty(_rpc.Sent);
        _events.Drain();
        Assert.Equal(["A:Rejected:4"], _ran);
        Assert.Equal([new DimensionId(2)], mod.RanIn);
        Assert.Equal(Somebody, Assert.Single(_rpc.Sent).Player);
    }

    /// <summary>
    /// Asked once, before any mod sees the event. A per-mod ladder asks it once per mod, which is the same
    /// answer at a cost that grows with how many mods are installed.
    /// </summary>
    [Fact]
    public void A_client_that_may_not_raise_it_gets_no_stage_but_rejected()
    {
        ReceiveFromPlayer(new Handlers("A", _ran), new Handlers("B", _ran));

        Assert.Equal(["A:Rejected:0", "B:Rejected:0"], _ran);
    }

    /// <summary>The server vouches for what it raises, so a bot can act as a player the policy would refuse.</summary>
    [Fact]
    public void The_server_raising_as_a_player_is_not_asked_the_policy()
    {
        OnServer(Replication.ServerAuthoritative, new Handlers("A", _ran)).RaiseAs(Somebody, new BlowEvent());
        _events.Drain();

        Assert.Contains("A:Apply:0", _ran);
    }

    // -- the dimension it runs in ----------------------------------------------------------------------

    /// <summary>An event with no subject goes to the main dimension, unless the server names another.</summary>
    [Fact]
    public void An_event_raised_in_a_dimension_runs_every_stage_there()
    {
        var instance = new DimensionId(3);
        var mod = new Handlers("A", _ran);

        OnServer(mod).RaiseIn(instance, new BlowEvent());
        _events.Drain();

        Assert.Equal([instance, instance, instance, instance], mod.RanIn);
    }

    /// <summary>A subject says where the event is, so naming a different dimension is a mistake.</summary>
    [Fact]
    public void An_event_raised_in_another_dimension_than_its_subjects_is_refused()
    {
        var api = _world.CreateEntityApi();
        var subject = _world.Create();
        _world.SetDimension(subject, new DimensionId(3));
        var mod = new Handlers("A", _ran);
        var server = OnServer(new Contract(EventScope.Server, Replication.Anyone, new EntityHandle(subject, api)), mod);

        Assert.Throws<ArgumentException>(() => server.RaiseIn(new DimensionId(4), new BlowEvent()));
        Assert.Empty(_ran);

        server.RaiseIn(new DimensionId(3), new BlowEvent());
        _events.Drain();
        Assert.Contains("A:Apply:0", _ran);
    }

    // -- the order mods run in -------------------------------------------------------------------------

    [Fact]
    public void A_mod_that_names_another_runs_behind_it_whatever_its_name_sorts_as()
    {
        OnServer(new Handlers("Second", _ran, "First"), new Handlers("First", _ran)).RaiseAs(PlayerId.Server, new BlowEvent());
        _events.Drain();

        Assert.Equal(["First:Apply:0", "Second:Apply:0"], _ran.Where(step => step.Contains(":Apply:")));
    }

    /// <summary>
    /// By name, not by the order the container handed them over in. That order is the order the mods loaded,
    /// which the server and a client do differently, and two mods applying one event in opposite orders on
    /// the two machines is a divergence nothing would report.
    /// </summary>
    [Fact]
    public void Mods_that_name_nobody_run_in_name_order()
    {
        OnServer(new Handlers("Z", _ran), new Handlers("A", _ran)).RaiseAs(PlayerId.Server, new BlowEvent());
        _events.Drain();

        Assert.Equal(["A:Apply:0", "Z:Apply:0"], _ran.Where(step => step.Contains(":Apply:")));
    }

    /// <summary>A client runs its mods in the same order the server ran them, or the two worlds diverge.</summary>
    [Fact]
    public void A_client_runs_its_mods_in_the_same_order()
    {
        var (_, relay) = OnClient(new Handlers("Second", _ran, "First"), new Handlers("First", _ran));

        relay.Deliver(Wire, Arriving(false, Somebody, 1));
        _events.Drain();

        Assert.Equal(["First:Apply:1", "Second:Apply:1"], _ran.Where(step => step.Contains(":Apply:")));
    }

    // -- an event nobody here handles ------------------------------------------------------------------

    /// <summary>
    /// A client that raises an event it declares no handler for still has a coordinator, because the
    /// declaration is in the Common project both sides share. Without one, a refusal of its own event would
    /// arrive on a code nothing is listening to and its guess would stand until the deadline took it back.
    /// </summary>
    [Fact]
    public void A_client_with_no_handlers_still_takes_its_guess_back_on_a_refusal()
    {
        var predictions = new PredictedRaiseRegistry(new GuessedValueRegistry(new PredictionDeltaHooks(), new FailOnErrorLogger()), new FailOnErrorLogger());
        var (_, relay) = OnClient(predictions);

        predictions.StartRaise(Wire, 0).Predicting(() => _ran.Add("guess")).Rollback(() => _ran.Add("undo"));

        relay.Deliver(Wire, Arriving(true, Me, 1, "Someone", 0));
        Assert.Equal(["guess"], _ran);
        _events.Drain();

        Assert.Equal(["guess", "undo"], _ran);
    }

    /// <summary>The server's refusal goes back to the player whose event it was, and to nobody else.</summary>
    [Fact]
    public void A_refusal_is_sent_to_the_origin()
    {
        ReceiveFromPlayer(new Handlers("A", _ran));

        Assert.Equal([Somebody], _rpc.Sent.Select(sent => sent.Player));
    }

    /// <summary>
    /// The relay delivers on its own thread, but a mod's handlers may touch the world, so they wait for the ECS
    /// thread's next update: a mod defining its own event never has to schedule anything itself.
    /// </summary>
    [Fact]
    public void A_client_runs_handlers_on_the_ecs_thread_whichever_thread_delivered_the_event()
    {
        var mod = new Handlers("A", _ran);
        var (_, relay) = OnClient(mod);

        OnAnotherThread(() => relay.Deliver(Wire, Arriving(false, Somebody, 3)));

        Assert.Empty(_ran);

        _ecs.Update();
        Assert.Empty(_ran);
        _events.Drain();

        Assert.Equal(["A:Apply:3", "A:Observe:3"], _ran);
        Assert.All(mod.RanOn, thread => Assert.Same(Thread.CurrentThread, thread));
    }

    /// <summary>Runs on a thread of its own and waits for it, which a task does not promise: a waited task may run inline.</summary>
    private static void OnAnotherThread(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });

        thread.Start();
        thread.Join();

        if (failure is not null)
            throw new InvalidOperationException("The other thread failed", failure);
    }

    [Fact]
    public void A_disposed_client_transport_stops_listening()
    {
        var (transport, relay) = OnClient(new Handlers("A", _ran));

        Assert.Equal(1, relay.Subscriptions);

        transport.Dispose();

        Assert.Equal(0, relay.Subscriptions);
    }

    [Fact]
    public void A_server_with_no_handlers_for_an_event_still_dispatches_it()
    {
        var coordinator = OnServer();

        coordinator.RaiseAs(PlayerId.Server, new BlowEvent());
        _events.Drain();

        Assert.Empty(_ran);
    }
}
