using System.Collections.Generic;
using Friflo.Engine.ECS;
using LiteNetLib.Utils;
using Microsoft.Extensions.Logging;
using ReadyM.Api.Multiplayer.ECS;
using ReadyM.Api.DI;
using ReadyM.Api.Helpers;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.Client;
using ReadyM.Api.Multiplayer.ECS.Managers;
using ReadyM.Api.Multiplayer.Interning;
using ReadyM.Api.Multiplayer.Protocol.Enums;
using ReadyM.Api.Multiplayer.RPC;
using ReadyM.Api.Multiplayer.Serialization;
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
/// One coordinator serves every declared event and only this side's handlers.
/// </summary>
public class NetworkedEventRegistryTests
{
    private readonly List<string> _ran = [];

    private readonly GameEventDeclarations _declarations = new(new FailOnErrorLogger());

    private struct KnockEvent : INetworkedEvent
    {
        public RelayMessageCode Code => RelayMessageCode.MinAnyCustomEvent;

        public void WriteNetwork(NetDataWriter writer, in NetworkSerializationContext context)
        {
        }
    }

    private sealed class Contract : INetworkedEventContract<KnockEvent>
    {
        public RelayMessageCode Code => RelayMessageCode.MinAnyCustomEvent;

        public EventScope Scope => EventScope.Server;

        public Replication Replication => Replication.Anyone;

        public EntityHandle? Subject(in KnockEvent networkEvent) => null;

        public bool TryArea(in KnockEvent networkEvent, out FullAreaId area)
        {
            area = default;
            return false;
        }

        public bool TryCell(in KnockEvent networkEvent, out FullCellId cell)
        {
            cell = default;
            return false;
        }

        public PlayerId Target(in KnockEvent networkEvent) => PlayerId.Invalid;

        public bool TryRead(INetworkedEventEntityReader entities, NetDataReader reader, in NetworkSerializationContext context, out KnockEvent networkEvent)
        {
            networkEvent = default;

            return true;
        }

        public void WriteReason(NetDataWriter writer, in NetworkSerializationContext context, object? reason)
        {
        }

        public object? ReadReason(NetDataReader reader, in NetworkSerializationContext context) => null;
    }

    /// <summary>
    /// Stands in for what a mod generates. The container builds it, so it takes what it needs the way a real
    /// one takes its handler classes.
    /// </summary>
    private abstract class Handlers(Ran ran) : IGameEventHandlers<KnockEvent>
    {
        public abstract string Mod { get; }

        public IReadOnlyList<string> After => [];

        public void Run(Stage stage, ref KnockEvent networkEvent, EventContext context)
        {
            if (stage == Stage.Apply)
                ran.Steps.Add(Mod);
        }
    }

    private sealed class Owner(Ran ran) : Handlers(ran)
    {
        public override string Mod => "Owner";
    }

    private sealed class Rules(Ran ran) : Handlers(ran)
    {
        public override string Mod => "Rules";
    }

    /// <summary>Registered so the container can hand the same list to whatever it builds.</summary>
    private sealed class Ran(List<string> steps)
    {
        public List<string> Steps { get; } = steps;
    }

    private sealed class Container : DependencyContainerBase;

    private Container Registered(
        RpcSide side, int declarations = 1)
    {
        var container = new Container();

        container.Init();
        container.RegisterSingleton<ILoggerFactory>(new LoggerFactory([new FailOnErrorLoggerProvider()]));
        container.RegisterSingleton<ILogger>(new FailOnErrorLogger());
        container.RegisterSingleton(new Ran(_ran));
        container.RegisterSingleton(new GameEventQueue(new FailOnErrorLogger(), side));
        container.RegisterSingleton<GameEventRegistry>();
        container.RegisterSingleton<GameEventCoordinator>();

        // The container owns the relay, so disposing the container disposes it
        var relay = new FakeRelay();
        container.RegisterSingleton(relay);
        // No shape is created here, so the harness's own assembly, which declares none, is enough
        relay.RegisterShapes(typeof(FakeRelay).Assembly);
        var api = relay.CreateEntityApi();
        // The container owns it, so disposing the container disposes it
        var transport = new FakeRpcRelay();
        container.RegisterSingleton(transport);
        var rpc = transport.CreateRpcApi();
        container.RegisterSingleton<IEntityApi>(api);
        container.RegisterSingleton(rpc);
        container.RegisterSingleton<IRpcClient>(new FakeRpcClient());
        container.RegisterSingleton<IInternedStringIndex>(new StubInternedStrings());
        container.RegisterSingleton<INetworkedEntityManager>(new FakeNetworkedEntities());
        container.RegisterSingleton<INetworkedEventEntityReader>(
            new NetworkedEventEntityReader(api, new FailOnErrorLogger()));
        var ecs = new PendingActionUpdater<CommandBufferSynced>(null!, new FailOnErrorLogger());
        ecs.SetThread(Thread.CurrentThread);
        container.RegisterSingleton<PendingActionScheduler<CommandBufferSynced>>(ecs);
        container.RegisterSingleton(new PredictedRaiseRegistry(new GuessedValueRegistry(new PredictionDeltaHooks(), new FailOnErrorLogger()), new FailOnErrorLogger()));
        container.RegisterSingleton<ServerEventScopes>();
        container.RegisterSingleton<ServerNetworkedEventPolicy>();
        container.RegisterSingleton(new ServerNetworkedEventSender(rpc, new ServerEntities(api), new FakePlayers()));

        for (var i = 0; i < declarations; i++)
        {
            _declarations.Declare<KnockEvent>(new Contract());
            _declarations.AddHandlers<Owner, KnockEvent>(RpcSide.Server);
            _declarations.AddHandlers<Rules, KnockEvent>(RpcSide.Server);
        }

        if (side == RpcSide.Server)
            _declarations.RegisterAll<ServerGameEventTransport>(container, side);
        else
            _declarations.RegisterAll<ClientGameEventTransport>(container, side);

        return container;
    }

    private Container OnServer() => Registered(RpcSide.Server);

    [Fact]
    public void Duplicate_inputs_to_the_world_registry_are_a_configuration_error()
    {
        var queue = new GameEventQueue(new FailOnErrorLogger(), RpcSide.Client);
        var duplicate = new LocalGameEventRegistration<EchoEvent>();
        var error = Assert.Throws<InvalidOperationException>(() => new GameEventRegistry(queue, [duplicate, duplicate]));
        Assert.Contains(nameof(EchoEvent), error.Message);
    }

    [Fact]
    public void A_declared_event_gets_one_coordinator_the_container_can_build()
    {
        using var container = OnServer();

        Assert.Same(
            container.Resolve<GameEventCoordinator>(), container.Resolve<GameEventCoordinator>());
    }

    /// <summary>
    /// The whole point of one coordinator rather than one dispatcher per mod: a raise reaches every mod's
    /// handlers. Resolving a dispatcher per mod handed back whichever one the container happened to pick.
    /// </summary>
    [Fact]
    public void A_raise_reaches_every_mods_handlers()
    {
        using var container = OnServer();

        container.StartHostedServices();
        container.Resolve<GameEventRegistry>().Access<KnockEvent>().Enqueue(default,
            new EventContext(PlayerId.Server, false, new EventCancellation(), DimensionId.Main));
        container.Resolve<GameEventCoordinator>().Drain();

        Assert.Equal(["Owner", "Rules"], _ran);
    }

    [Fact]
    public void The_server_transport_listens_only_during_its_hosted_lifetime()
    {
        using var container = OnServer();
        var relay = container.Resolve<FakeRpcRelay>();
        var contract = container.Resolve<GameEventRegistry>().Access<KnockEvent>().Contract!;
        void Deliver() => relay.Deliver(contract.Code, new PlayerId(3), new NetDataWriter(), DimensionId.Main);

        Assert.Throws<KeyNotFoundException>(Deliver);
        container.StartHostedServices();
        Deliver();
        container.Resolve<GameEventCoordinator>().Drain();
        Assert.Equal(["Owner", "Rules"], _ran);

        container.Resolve<IGameEventTransport>().Dispose();
        Assert.Throws<KeyNotFoundException>(Deliver);
    }

    /// <summary>An assembly loaded into two contexts declares its events twice.</summary>
    [Fact]
    public void Declaring_everything_twice_still_raises_each_handler_once()
    {
        using var container = Registered(
            RpcSide.Server, declarations: 2);

        container.StartHostedServices();
        container.Resolve<GameEventRegistry>().Access<KnockEvent>().Enqueue(default,
            new EventContext(PlayerId.Server, false, new EventCancellation(), DimensionId.Main));
        container.Resolve<GameEventCoordinator>().Drain();

        Assert.Equal(["Owner", "Rules"], _ran);
    }

    /// <summary>
    /// A client gets a coordinator for the same event, from the same declaration, because the Common project
    /// that declared it is on both machines. It has no server handler set in it: a Validate running on a
    /// client is the thing the stages exist to prevent.
    /// </summary>
    [Fact]
    public void A_client_gets_a_coordinator_without_the_servers_handlers()
    {
        using var container = Registered(RpcSide.Client, declarations: 2);
        var relay = Assert.IsType<FakeRpcClient>(container.Resolve<IRpcClient>());
        Assert.Equal(0, relay.Subscriptions);

        container.StartHostedServices();

        Assert.NotNull(container.Resolve<GameEventCoordinator>());
        Assert.Empty(container.ResolveAll<IGameEventHandlers<KnockEvent>>());
        Assert.Equal(1, relay.Subscriptions);
        var transport = Assert.Single(container.ResolveAll<IGameEventTransport>());
        transport.Dispose();
        transport.Dispose();
        Assert.Equal(0, relay.Subscriptions);
    }
}
