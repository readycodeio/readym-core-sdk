using System.Collections.Generic;
using Friflo.Engine.ECS;
using LiteNetLib.Utils;
using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;
using ReadyM.Api.ECS.Registry;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Helpers;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.Client;
using ReadyM.Api.Multiplayer.ECS;
using ReadyM.Api.Multiplayer.ECS.Registry;
using ReadyM.Api.Multiplayer.Protocol.Enums;
using ReadyM.Api.Multiplayer.RPC;
using ReadyM.SDK.Attributes;
using ReadyM.SDK.Client.Events;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Events;
using ReadyM.SDK.Events.Registry;
using ReadyM.SDK.Server.Entities;
using ReadyM.SDK.Server.Events;
using ReadyM.SDK.TestHarness;
using Xunit;

namespace ReadyM.SDK.Tests.Events;

/// <summary>
/// What a side gets out of the registrations generated code makes, as a component registry does: one coordinator per
/// declared event, built from every handler set this side declared for it. Generated code never names a
/// coordinator, so this is the only place the two halves meet.
/// </summary>
public class NetworkedEventRegistrationTests
{
    private readonly Ran _ran = new();

    private readonly FakeRpcClient _client = new();

    private readonly FakeRpcRelay _relay = new();

    private struct Knock : INetworkedEvent
    {
        public RelayMessageCode Code => RelayMessageCode.MinAnyCustomEvent;

        public void Serialize(NetDataWriter writer)
        {
        }
    }

    private sealed class Contract : INetworkedEventContract<Knock>
    {
        public RelayMessageCode Code => RelayMessageCode.MinAnyCustomEvent;

        public EventScope Scope => EventScope.Server;

        public Policy Policy => Policy.Anyone;

        public EntityHandle? Subject(in Knock networkEvent) => null;

        public bool TryArea(in Knock networkEvent, out FullAreaId area)
        {
            area = default;
            return false;
        }

        public bool TryCell(in Knock networkEvent, out FullCellId cell)
        {
            cell = default;
            return false;
        }

        public PlayerId Target(in Knock networkEvent) => PlayerId.Invalid;

        public bool TryRead(INetworkedEventEntityReader entities, NetDataReader reader, out Knock networkEvent)
        {
            networkEvent = default;

            return true;
        }

        public void WriteReason(NetDataWriter writer, object? reason)
        {
        }

        public object? ReadReason(NetDataReader reader) => null;
    }

    /// <summary>
    /// Stands in for what a mod generates. The container builds it, so it takes what it needs the way a real
    /// one takes its handler classes.
    /// </summary>
    private abstract class Handlers : INetworkedEventHandlers<Knock>
    {
        private readonly Ran _ran;

        protected Handlers(Ran ran)
        {
            _ran = ran;
            _ran.Built.Add(GetType().Name);
        }

        public abstract string Mod { get; }

        public IReadOnlyList<string> After => [];

        public void Run(Stage stage, ref Knock networkEvent, EventContext context)
        {
            if (stage == Stage.Apply)
                _ran.Steps.Add(Mod);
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

    private sealed class Viewer(Ran ran) : Handlers(ran)
    {
        public override string Mod => "Viewer";
    }

    /// <summary>A client mod's handlers that raise events too, as the game's event bridges do.</summary>
    private sealed class Raiser(Ran ran, INetworkedEvents events) : Handlers(ran)
    {
        public INetworkedEvents Events { get; } = events;

        public override string Mod => "Raiser";
    }

    /// <summary>Registered so the container can hand the same lists to whatever it builds.</summary>
    private sealed class Ran
    {
        public List<string> Steps { get; } = [];

        public List<string> Built { get; } = [];
    }

    private sealed class Container : DependencyContainerBase;

    private Container Services(RpcSide side)
    {
        var container = new Container();

        container.Init();
        container.RegisterSingleton<ILoggerFactory>(new LoggerFactory([new FailOnErrorLoggerProvider()]));
        container.RegisterSingleton<ILogger>(new FailOnErrorLogger());
        container.RegisterSingleton(_ran);

        // The container owns the relay, so disposing the container disposes it
        var relay = new FakeRelay();
        container.RegisterSingleton(relay);
        // No shape is created here, so the harness's own assembly, which declares none, is enough
        relay.RegisterShapes(typeof(FakeRelay).Assembly);
        var api = relay.CreateEntityApi();
        // The container owns it, so disposing the container disposes it
        var rpc = _relay.CreateRpcApi();
        container.RegisterSingleton<IEntityApi>(api);
        container.RegisterSingleton(rpc);
        container.RegisterSingleton<IRpcClient>(_client);
        container.RegisterSingleton<INetworkedEventEntityReader>(
            new NetworkedEventEntityReader(api, new FailOnErrorLogger()));
        container.RegisterSingleton<PendingActionScheduler<CommandBufferSynced>>(
            new PendingActionUpdater<CommandBufferSynced>(null!, new FailOnErrorLogger()));
        container.RegisterSingleton(new PredictedRaiseRegistry(new GuessedValueRegistry(new PredictionDeltaHooks())));
        container.RegisterSingleton<ServerNetworkedEventScopes>();
        container.RegisterSingleton<ServerNetworkedEventPolicy>();
        container.RegisterSingleton(new ServerNetworkedEventSender(rpc, new ServerEntities(api), new FakePlayers()));
        container.RegisterSingleton<ServerNetworkedEvents>();
        container.RegisterMapping<IServerNetworkedEvents, ServerNetworkedEvents>();

        container.RegisterSingleton<NetworkedEventHandlerRegistry>();

        if (side == RpcSide.Server)
        {
            container.RegisterSingleton(ServerSideSettings.ServerSide());
            container.RegisterSingleton<INetworkedEventRegistry, ModNetworkedEventRegistry>();
            container.RegisterSingleton<ServerNetworkedEventSynchronizer>();
        }
        else
        {
            container.RegisterSingleton(ServerSideSettings.Client());
            container.RegisterSingleton<INetworkedEventRegistry, NetworkedEventRegistry>();
            container.RegisterSingleton<ClientNetworkedEventSynchronizer>();
        }

        return container;
    }

    /// <summary>What an assembly's generated helper does for the event and two server mods' handlers.</summary>
    private static void Register(IDependencyContainer services)
    {
        NetworkedEventRegistrationHelper.Register<Knock>(services, new Contract());
        NetworkedEventHandlerRegistrationHelper.Register<Owner, Knock>(services, RpcSide.Server);
        NetworkedEventHandlerRegistrationHelper.Register<Rules, Knock>(services, RpcSide.Server);
    }

    private Container Registered(RpcSide side)
    {
        var container = Services(side);
        Register(container);

        return container;
    }

    /// <summary>What the server sends a client: the header, then the event, which has no members.</summary>
    private static NetDataWriter Arriving()
    {
        var message = new NetDataWriter();
        new NetworkedEventHeader(false, new PlayerId(2)).Write(message);

        return message;
    }

    [Fact]
    public void Only_building_the_handler_registry_builds_the_handler_sets()
    {
        using var container = Registered(RpcSide.Server);

        container.Resolve<INetworkedEventRegistry>();

        Assert.Empty(_ran.Built);

        container.Resolve<NetworkedEventHandlerRegistry>();

        Assert.Equal(["Owner", "Rules"], _ran.Built);
    }

    /// <summary>
    /// The whole point of one coordinator rather than one dispatcher per mod: a raise reaches every mod's
    /// handlers. Resolving a dispatcher per mod handed back whichever one the container happened to pick.
    /// </summary>
    [Fact]
    public void A_raise_reaches_every_mods_handlers()
    {
        using var container = Registered(RpcSide.Server);

        container.Resolve<IServerNetworkedEvents>().Raise(new Knock());

        Assert.Equal(["Owner", "Rules"], _ran.Steps);
    }

    /// <summary>Starting it is what makes each coordinator listen, so a host that starts its services must be able to.</summary>
    [Fact]
    public void The_coordinators_start_with_the_containers_other_services()
    {
        using var container = Registered(RpcSide.Server);

        container.StartHostedServices();

        _relay.Deliver(RelayMessageCode.MinAnyCustomEvent, new PlayerId(2), new NetDataWriter(), DimensionId.Main);
        Assert.Equal(["Owner", "Rules"], _ran.Steps);
    }

    /// <summary>An assembly registered twice declares its events and handlers twice.</summary>
    [Fact]
    public void Registering_everything_twice_still_raises_each_handler_once()
    {
        using var container = Registered(RpcSide.Server);
        Register(container);

        container.Resolve<IServerNetworkedEvents>().Raise(new Knock());

        Assert.Equal(["Owner", "Rules"], _ran.Steps);
    }

    /// <summary>
    /// A client gets a coordinator for the same event, from the same declaration, because the Common project
    /// that declared it is on both machines. It has no server handler set in it: a Validate running on a
    /// client is the thing the stages exist to prevent.
    /// </summary>
    [Fact]
    public void A_client_runs_its_own_handler_sets_and_not_the_servers()
    {
        using var container = Registered(RpcSide.Client);
        NetworkedEventHandlerRegistrationHelper.Register<Viewer, Knock>(container, RpcSide.Client);
        container.StartHostedServices();

        _client.Deliver(RelayMessageCode.MinAnyCustomEvent, Arriving());

        Assert.Equal(1, _client.Subscriptions);
        Assert.Equal(["Viewer"], _ran.Steps);
    }

    /// <summary>
    /// A client mod's handlers often raise events, so they take INetworkedEvents. Were the raiser to take the handler sets
    /// or the coordinators, building it would need itself.
    /// </summary>
    [Fact]
    public void A_client_handler_set_that_raises_events_builds_with_the_coordinators()
    {
        using var container = Services(RpcSide.Client);
        container.RegisterSingleton(
            new ArchetypeRegistry(new EntityStore(), new FailOnErrorLogger(), Array.Empty<IArchetypeRegistration>(), []));
        container.RegisterSingleton<ClientNetworkedEvents>();
        container.RegisterMapping<INetworkedEvents, ClientNetworkedEvents>();
        NetworkedEventRegistrationHelper.Register<Knock>(container, new Contract());
        NetworkedEventHandlerRegistrationHelper.Register<Raiser, Knock>(container, RpcSide.Client);

        container.Resolve<ClientNetworkedEventSynchronizer>().OnScopeStart();

        Assert.Equal(1, _client.Subscriptions);
        Assert.Equal(["Raiser"], _ran.Built);
    }

    /// <summary>Collects the events a registry hands a consumer.</summary>
    private sealed class CollectEventsCallback : INetworkedEventRegistryCallback
    {
        public List<string> Events { get; } = [];

        public void AcceptEvent<T>(INetworkedEventRegistry registry, INetworkedEventContract<T> contract)
            where T : struct, INetworkedEvent
            => Events.Add(typeof(T).Name);

        public void AcceptModEvent(INetworkedEventRegistry registry, RelayMessageCode code, string name)
            => Events.Add(name);
    }

    private sealed class Registration(Action<INetworkedEventRegistry> register) : INetworkedEventRegistration
    {
        public void Register(INetworkedEventRegistry registry) => register(registry);
    }

    [Fact]
    public void The_registry_hands_out_every_event_in_registration_order()
    {
        var registry = new NetworkedEventRegistry([new Registration(events => events
            .RegisterModEvent((RelayMessageCode)60001, "Cheer (Mod)")
            .RegisterEvent(new Contract()))], new FailOnErrorLogger());
        var callback = new CollectEventsCallback();

        registry.Accept(callback);

        Assert.Equal(["Cheer (Mod)", "Knock"], callback.Events);
    }

    [Fact]
    public void The_registry_is_read_only_after_construction_and_registered_only_during_it()
    {
        var registry = new NetworkedEventRegistry([], new FailOnErrorLogger());

        Assert.Throws<InvalidOperationException>(() => registry.RegisterEvent(new Contract()));
        Assert.Throws<InvalidOperationException>(() => registry.RegisterModEvent((RelayMessageCode)60001, "Cheer (Mod)"));
        Assert.Throws<InvalidOperationException>(() => new NetworkedEventRegistry([new Registration(events => events.Accept(new CollectEventsCallback()))], new FailOnErrorLogger()));
    }

    [Fact]
    public void Registering_an_event_twice_throws_naming_it()
    {
        var thrown = Assert.Throws<InvalidOperationException>(() => new NetworkedEventRegistry(
            [new Registration(events => events.RegisterEvent(new Contract()).RegisterEvent(new Contract()))], new FailOnErrorLogger()));

        Assert.Contains("Knock", thrown.Message);
    }

    [Fact]
    public void Two_mod_events_under_one_code_throw_naming_both()
    {
        var thrown = Assert.Throws<InvalidOperationException>(() => new NetworkedEventRegistry(
            [new Registration(events => events
                .RegisterModEvent((RelayMessageCode)60001, "Cheer (Mod)")
                .RegisterModEvent((RelayMessageCode)60001, "Boo (Mod)"))], new FailOnErrorLogger()));

        Assert.Contains("Cheer (Mod)", thrown.Message);
        Assert.Contains("Boo (Mod)", thrown.Message);
        Assert.Contains("60001", thrown.Message);
    }

    [Fact]
    public void A_mod_event_without_a_name_throws()
        => Assert.Throws<ArgumentException>(() => new NetworkedEventRegistry(
            [new Registration(events => events.RegisterModEvent((RelayMessageCode)60001, ""))], new FailOnErrorLogger()));

    [Fact]
    public void The_twin_refuses_a_mod_event_without_a_type()
        => Assert.Throws<NotSupportedException>(() => new ModNetworkedEventRegistry(
            [new Registration(events => events.RegisterModEvent((RelayMessageCode)60001, "Cheer (Mod)"))]));
}
