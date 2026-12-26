using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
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

        if (side == RpcSide.Server)
        {
            container.RegisterSingleton<INetworkedEventRegistry, ModNetworkedEventRegistry>();
            container.RegisterSingleton<ServerNetworkedEventCoordinatorRegistry>();
        }
        else
        {
            container.RegisterSingleton<INetworkedEventRegistry, ClientNetworkedEventRegistry>();
            container.RegisterSingleton<ClientNetworkedEventCoordinatorRegistry>();
        }

        return container;
    }

    /// <summary>What an assembly's generated helper does for the event and two server mods' handlers.</summary>
    private static void Declare(IDependencyContainer services)
    {
        NetworkedEventRegistrationHelper.Register<Knock>(services, new Contract());
        NetworkedEventRegistrationHelper.RegisterHandlers<Owner, Knock>(services, RpcSide.Server);
        NetworkedEventRegistrationHelper.RegisterHandlers<Rules, Knock>(services, RpcSide.Server);
    }

    private Container Declared(RpcSide side)
    {
        var container = Services(side);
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
    public void Declaring_builds_nothing_and_building_the_registry_builds_every_handler_set()
    {
        using var container = Declared(RpcSide.Server);

        Assert.Empty(_ran.Built);

        container.Resolve<INetworkedEventRegistry>();

        Assert.Equal(["Owner", "Rules"], _ran.Built);
    }

    /// <summary>
    /// The whole point of one coordinator rather than one dispatcher per mod: a raise reaches every mod's
    /// handlers. Resolving a dispatcher per mod handed back whichever one the container happened to pick.
    /// </summary>
    [Fact]
    public void A_raise_reaches_every_mods_handlers()
    {
        using var container = Declared(RpcSide.Server);

        container.Resolve<IServerNetworkedEvents>().Raise(new Knock());

        Assert.Equal(["Owner", "Rules"], _ran.Steps);
    }

    /// <summary>Starting it is what makes each coordinator listen, so a host that starts its services must be able to.</summary>
    [Fact]
    public void The_coordinators_start_with_the_containers_other_services()
    {
        using var container = Declared(RpcSide.Server);

        container.StartHostedServices();

        _relay.Deliver(RelayMessageCode.MinAnyCustomEvent, new PlayerId(2), new NetDataWriter(), DimensionId.Main);
        Assert.Equal(["Owner", "Rules"], _ran.Steps);
    }

    /// <summary>An assembly registered twice declares its events and handlers twice.</summary>
    [Fact]
    public void Declaring_everything_twice_still_raises_each_handler_once()
    {
        using var container = Declared(RpcSide.Server);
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
        using var container = Declared(RpcSide.Client);
        NetworkedEventRegistrationHelper.RegisterHandlers<Viewer, Knock>(container, RpcSide.Client);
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
        NetworkedEventRegistrationHelper.RegisterHandlers<Raiser, Knock>(container, RpcSide.Client);

        container.Resolve<ClientNetworkedEventCoordinatorRegistry>();

        Assert.Equal(["Raiser"], _ran.Built);
    }

    /// <summary>Collects what the registry hands a consumer: each event's type and the mods whose handlers it has.</summary>
    private sealed class Collect : INetworkedEventRegistryCallback
    {
        public List<(Type Event, string Mods)> Events { get; } = [];

        void INetworkedEventRegistryCallback.AcceptEvent<T>(
            INetworkedEventContract<T> contract, IReadOnlyList<INetworkedEventHandlers<T>> handlers)
            => Events.Add((typeof(T), string.Join(",", handlers.Select(set => set.Mod))));
    }

    private static List<(Type Event, string Mods)> Read(INetworkedEventRegistry registry)
    {
        var collect = new Collect();
        registry.Accept(collect);

        return collect.Events;
    }

    /// <summary>An event struct of the same name in an assembly of the same name each time, as two loaded copies of one have.</summary>
    private static Type EmitCopy()
    {
        var type = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("Mod.Common"), AssemblyBuilderAccess.Run)
            .DefineDynamicModule("Mod.Common")
            .DefineType("Mod.Common.Knock", TypeAttributes.Public | TypeAttributes.Sealed, typeof(ValueType), [typeof(INetworkedEvent)]);

        foreach (var method in typeof(INetworkedEvent).GetInterfaces().Append(typeof(INetworkedEvent)).SelectMany(type0 => type0.GetMethods()))
        {
            var body = type.DefineMethod(method.Name, MethodAttributes.Public | MethodAttributes.Virtual, method.ReturnType,
                [.. method.GetParameters().Select(parameter => parameter.ParameterType)]).GetILGenerator();
            body.ThrowException(typeof(NotSupportedException));
        }

        return type.CreateType();
    }

    private sealed class CopyContract<T> : INetworkedEventContract<T> where T : struct, INetworkedEvent
    {
        public RelayMessageCode Code => RelayMessageCode.MinAnyCustomEvent;

        public EventScope Scope => EventScope.Server;

        public Policy Policy => Policy.Anyone;

        public EntityHandle? Subject(in T networkEvent) => throw new NotSupportedException();

        public bool TryArea(in T networkEvent, out FullAreaId area) => throw new NotSupportedException();

        public bool TryCell(in T networkEvent, out FullCellId cell) => throw new NotSupportedException();

        public PlayerId Target(in T networkEvent) => throw new NotSupportedException();

        public bool TryRead(INetworkedEventEntityReader entities, NetDataReader reader, out T networkEvent) => throw new NotSupportedException();

        public void WriteReason(NetDataWriter writer, object? reason) => throw new NotSupportedException();

        public object? ReadReason(NetDataReader reader) => throw new NotSupportedException();
    }

    private sealed class CopyHandlers<T> : INetworkedEventHandlers<T> where T : struct, INetworkedEvent
    {
        public string Mod => "Copy";

        public IReadOnlyList<string> After => [];

        public void Run(Stage stage, ref T networkEvent, EventContext context) => throw new NotSupportedException();
    }

    private static void DeclareCopy<T>(IDependencyContainer services, bool withHandlers) where T : struct, INetworkedEvent
    {
        NetworkedEventRegistrationHelper.Register<T>(services, new CopyContract<T>());

        if (withHandlers)
            NetworkedEventRegistrationHelper.RegisterHandlers<CopyHandlers<T>, T>(services, RpcSide.Server);
    }

    private static void DeclareCopy(IDependencyContainer services, Type networkedEvent, bool withHandlers)
        => typeof(NetworkedEventRegistrationTests)
            .GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
            .Single(method => method is { Name: nameof(DeclareCopy), IsGenericMethodDefinition: true })
            .MakeGenericMethod(networkedEvent)
            .Invoke(null, [services, withHandlers]);

    /// <summary>One entry whichever copy comes first: the one this side's handlers name, else the first.</summary>
    [Theory]
    [InlineData(false, false, 0)]
    [InlineData(true, false, 0)]
    [InlineData(false, true, 1)]
    public void An_event_of_two_copies_of_an_assembly_is_one_entry(bool firstHasHandlers, bool secondHasHandlers, int expected)
    {
        using var container = Services(RpcSide.Server);
        Type[] copies = [EmitCopy(), EmitCopy()];
        DeclareCopy(container, copies[0], firstHasHandlers);
        DeclareCopy(container, copies[1], secondHasHandlers);

        var entry = Assert.Single(Read(container.Resolve<INetworkedEventRegistry>()));

        Assert.NotEqual(copies[0], copies[1]);
        Assert.Equal(copies[expected], entry.Event);
        Assert.Equal(firstHasHandlers || secondHasHandlers ? "Copy" : "", entry.Mods);
    }

    private sealed class ReadsEarly : INetworkedEventRegistration
    {
        public void Register(INetworkedEventRegistry registry) => registry.Accept(new Collect());
    }

    [Fact]
    public void The_registry_is_read_only_after_construction_and_registered_only_during_it()
    {
        INetworkedEventRegistry registry = new ModNetworkedEventRegistry([]);

        Assert.Throws<InvalidOperationException>(() => registry.RegisterEvent(new Contract()));
        Assert.Throws<InvalidOperationException>(() => registry.RegisterHandlers(RpcSide.Server, new CopyHandlers<Knock>()));
        Assert.Throws<InvalidOperationException>(() => new ModNetworkedEventRegistry([new ReadsEarly()]));
    }
}
