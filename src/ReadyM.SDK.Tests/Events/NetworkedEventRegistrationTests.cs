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
using ReadyM.Api.Multiplayer.Protocol.Enums;
using ReadyM.Api.Multiplayer.RPC;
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
/// What a side gets out of the registrations generated code makes, as a component registry does: one coordinator per
/// declared event, built by its table from every handler set this side declared for it. Generated code never names a
/// coordinator, so this is the only place the two halves meet.
/// </summary>
public class NetworkedEventRegistrationTests
{
    private readonly Ran _ran = new();

    private readonly FakeRpcClient _client = new();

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

    private Container Services()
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
        var rpc = new FakeRpcRelay().CreateRpcApi();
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
        container.RegisterSingleton<ServerNetworkedEventTable>();
        container.RegisterSingleton<ClientNetworkedEventTable>();

        return container;
    }

    /// <summary>What an assembly's generated helper does for the event and two server mods' handlers.</summary>
    private static void Declare(IDependencyContainer services)
    {
        NetworkedEventRegistrationHelper.Register<Knock>(services, new Contract());
        NetworkedEventRegistrationHelper.RegisterHandlers<Owner, Knock>(services, RpcSide.Server);
        NetworkedEventRegistrationHelper.RegisterHandlers<Rules, Knock>(services, RpcSide.Server);
    }

    private Container Declared()
    {
        var container = Services();
        Declare(container);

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
    public void Declaring_builds_nothing_and_building_the_table_builds_every_handler_set()
    {
        using var container = Declared();

        Assert.Empty(_ran.Built);

        container.Resolve<ServerNetworkedEventTable>();

        Assert.Equal(["Owner", "Rules"], _ran.Built);
    }

    /// <summary>
    /// The whole point of one coordinator rather than one dispatcher per mod: a raise reaches every mod's
    /// handlers. Resolving a dispatcher per mod handed back whichever one the container happened to pick.
    /// </summary>
    [Fact]
    public void A_raise_reaches_every_mods_handlers()
    {
        using var container = Declared();

        container.Resolve<IServerNetworkedEvents>().Raise(new Knock());

        Assert.Equal(["Owner", "Rules"], _ran.Steps);
    }

    /// <summary>Starting it is what makes each coordinator listen, so a host that starts its services must be able to.</summary>
    [Fact]
    public void The_tables_start_with_the_containers_other_services()
    {
        using var container = Declared();

        container.StartHostedServices();

        Assert.Equal(1, _client.Subscriptions);
        container.Resolve<IServerNetworkedEvents>().Raise(new Knock());
        Assert.Equal(["Owner", "Rules"], _ran.Steps);
    }

    /// <summary>An assembly registered twice declares its events and handlers twice.</summary>
    [Fact]
    public void Declaring_everything_twice_still_raises_each_handler_once()
    {
        using var container = Declared();
        Declare(container);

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
        using var container = Declared();
        NetworkedEventRegistrationHelper.RegisterHandlers<Viewer, Knock>(container, RpcSide.Client);
        container.StartHostedServices();

        _client.Deliver(RelayMessageCode.MinAnyCustomEvent, Arriving());

        Assert.Equal(1, _client.Subscriptions);
        Assert.Equal(["Viewer"], _ran.Steps);
    }

    /// <summary>
    /// A client mod's handlers often raise events, so they take INetworkedEvents. Were the raiser also the table that
    /// takes the handler sets, building it would need itself.
    /// </summary>
    [Fact]
    public void A_client_handler_set_that_raises_events_builds_with_the_table()
    {
        using var container = Services();
        container.RegisterSingleton(
            new ArchetypeRegistry(new EntityStore(), new FailOnErrorLogger(), Array.Empty<IArchetypeRegistration>(), []));
        container.RegisterSingleton<ClientNetworkedEvents>();
        container.RegisterMapping<INetworkedEvents, ClientNetworkedEvents>();
        NetworkedEventRegistrationHelper.Register<Knock>(container, new Contract());
        NetworkedEventRegistrationHelper.RegisterHandlers<Raiser, Knock>(container, RpcSide.Client);

        container.Resolve<ClientNetworkedEventTable>();

        Assert.Equal(["Raiser"], _ran.Built);
    }
}
