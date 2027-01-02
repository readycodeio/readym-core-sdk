using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer;
using ReadyM.Api.Multiplayer.Client;
using ReadyM.Api.Multiplayer.ConflictResolution;
using ReadyM.Api.Multiplayer.ECS;
using ReadyM.Api.Multiplayer.ECS.Systems;
using ReadyM.Api.Multiplayer.RPC;
using ReadyM.Relay.Server.Sdk.Ecs.Systems;
using ReadyM.SDK.Attributes;
using ReadyM.SDK.Client;
using ReadyM.SDK.Client.Events;
using ReadyM.SDK.Client.Relay;
using ReadyM.SDK.Client.Systems;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Events;
using ReadyM.SDK.Lua;
using ReadyM.SDK.Server;
using ReadyM.SDK.Server.Dimensions;
using ReadyM.SDK.Server.Events;
using ReadyM.SDK.Server.Systems;
using ReadyM.SDK.TestHarness;
using ReadyM.SDK.Tests.Rpc;

namespace ReadyM.SDK.Tests.Events;

[GameEvent(Replication.None)]
public partial struct LocalBellEvent
{
    public partial int Count { get; set; }
}

[GameEvent(Replication.None)]
public partial struct EchoEvent
{
    public partial int Count { get; set; }
}

internal sealed class Bells(IGameEvents events)
{
    public List<string> Heard { get; } = [];
    public List<DimensionId> Dimensions { get; } = [];
    public List<bool> Authoring { get; } = [];

    [EventHandler(Stage.Validate)]
    public void Check(in LocalBellEvent bell, EventContext context)
    {
        Heard.Add($"Check {bell.Count}");
        Authoring.Add(ComponentWriteContext.Current.AutoMarkApiOnWrite);
        Dimensions.Add(context.Dimension);
        if (bell.Count < 0)
            context.Cancel();
    }

    [EventHandler(Stage.Filter)]
    public void Double(ref LocalBellEvent bell) => bell.Count *= 2;

    [EventHandler(Stage.Apply)]
    public void Ring(in LocalBellEvent bell, EventContext context)
    {
        Heard.Add($"Ring {bell.Count} from {context.Origin.RawValue}");
        events.Raise(new EchoEvent { Count = bell.Count });
    }

    [EventHandler(Stage.Observe)]
    public void Done(in LocalBellEvent bell) => Heard.Add($"Done {bell.Count}");

    [EventHandler(Stage.Rejected)]
    public void Refused(in LocalBellEvent bell, EventContext context) => Heard.Add($"Refused {bell.Count} in {context.Dimension.Value}");

    [EventHandler(Stage.Observe)]
    public void Echo(in EchoEvent echo) => Heard.Add($"Echo {echo.Count}");
}

public sealed class LocalGameEventTests
{
    [Fact]
    public void Lua_declares_a_local_event_without_a_scope()
    {
        var options = new Neo.IronLua.LuaTable { ["Replication"] = Replication.None };
        var bell = LuaReading.Event("Bell", options);
        Assert.Contains("[GameEvent(Replication.None)]", LuaModSource.Types("Messages", [bell]));
    }

    [Theory]
    [InlineData("LocalBellEvent", "Rejected", "Stage.Rejected only runs on the server for LocalBellEvent")]
    [InlineData("LocalBellEvent", "Filter", "Stage.Filter only runs on the server for LocalBellEvent")]
    [InlineData("ShoutEvent", "Validate", "Stage.Validate only runs on the server for ShoutEvent")]
    [InlineData("Stage", "Observe", "Stage is not a game event")]
    public void Lua_reports_unavailable_client_handlers(string type, string stage, string message)
    {
        using var services = Create();
        using var mods = new LuaMods();
        mods.Include([typeof(LocalBellEvent).Assembly, typeof(ExternalMod.ShoutEvent).Assembly]);
        var types = new LuaTypes([typeof(LocalBellEvent).Assembly, typeof(ExternalMod.ShoutEvent).Assembly, typeof(Stage).Assembly]);
        using var lua = new LuaMod("Listen", AppContext.BaseDirectory, types, new FailOnErrorLogger(), client: true, mods: mods);
        lua.Register<Listener>(services);
        lua.Start(services, "client");

        lua.RunForTests("gameEvents.On[ShoutEvent](Stage.Rejected, function() end)");
        lua.RunForTests("gameEvents.On[LocalBellEvent](Stage.Observe, function() end)");
        var error = Assert.Throws<ArgumentException>(() =>
            lua.RunForTests($"gameEvents.On[{type}](Stage.{stage}, function() end)"));
        Assert.Equal(message, error.Message);
    }

    private sealed class Container : DependencyContainerBase;

    private static Container Create()
    {
        var services = new Container();
        services.Init();
        services.RegisterSingleton<ILoggerFactory>(new LoggerFactory([new FailOnErrorLoggerProvider()]));
        services.RegisterSingleton<ILogger>(new FailOnErrorLogger());
        return services;
    }

    private sealed class Clock : INetworkTime
    {
        public uint GetCurrentTime() => 1;
    }

    private sealed class RaiseBells(IServerGameEvents events, Bells bells) : ModSystemBase
    {
        protected override void OnUpdate(UpdateTick tick)
        {
            events.RaiseAs(new PlayerId(4), new LocalBellEvent { Count = 3 });
            events.RaiseIn(new DimensionId(9), new LocalBellEvent { Count = -1 });
            Assert.Empty(bells.Heard);
            bells.Heard.Add("Raised");
        }
    }

    [Fact]
    public void Each_world_has_its_own_complete_registry_before_handlers_start()
    {
        using var relay = new FakeRelay();
        relay.RegisterShapes(typeof(FakeRelay).Assembly);
        using var first = World();
        using var second = World();

        var access = first.Resolve<GameEventRegistry>().Access<LocalBellEvent>();
        Assert.Null(access.Contract);
        Assert.NotSame(access, second.Resolve<GameEventRegistry>().Access<LocalBellEvent>());
        first.StartHostedServices();
        second.StartHostedServices();

        first.Resolve<IGameEvents>().Raise(new LocalBellEvent { Count = 2 });
        second.Resolve<IGameEvents>().Raise(new LocalBellEvent { Count = 5 });
        var a = first.Resolve<Bells>();
        var b = second.Resolve<Bells>();
        Assert.Empty(a.Heard);
        Assert.Empty(b.Heard);

        first.Resolve<ModTickSystems>().Tick(0.1f, 0.1f);
        Assert.Equal(["Check 2", $"Ring 4 from {PlayerId.Server.RawValue}", "Done 4", "Echo 4"], a.Heard);
        Assert.Empty(b.Heard);
        second.Resolve<ModTickSystems>().Tick(0.1f, 0.1f);
        Assert.Equal(["Check 5", $"Ring 10 from {PlayerId.Server.RawValue}", "Done 10", "Echo 10"], b.Heard);

        Container World()
        {
            var services = Create();
            services.RegisterSingleton<IEntityApi>(relay.CreateEntityApi());
            ServerSdk.Register(services);
            services.RegisterSingleton<Bells>();
            services.RegisterSingleton<INetworkTime, Clock>();
            services.RegisterSingleton<IChangeTrackingStore, StubChangeTracking>();
            services.RegisterSingleton<ModTickSystems>();
            ServerSdk.RegisterModDeclarations(services, [typeof(LocalBellEvent).Assembly], new FailOnErrorLogger());
            return services;
        }
    }

    [Fact]
    public void One_server_tick_runs_the_mod_then_its_events_as_author_after_duplicate_scans()
    {
        using var relay = new FakeRelay();
        relay.RegisterShapes(typeof(FakeRelay).Assembly);
        using var services = Create();
        services.RegisterSingleton<IEntityApi>(relay.CreateEntityApi());
        ServerSdk.Register(services);
        services.RegisterSingleton<Bells>();
        services.RegisterSingleton<INetworkTime, Clock>();
        services.RegisterSingleton<IChangeTrackingStore, StubChangeTracking>();
        services.RegisterSingleton<ModTickSystems>();
        services.RegisterSingleton<ModSystemBase, RaiseBells>();
        var assembly = typeof(LocalBellEvent).Assembly;
        ServerSdk.RegisterModDeclarations(services, [assembly], new FailOnErrorLogger());
        ServerSdk.RegisterModDeclarations(services, [assembly], new FailOnErrorLogger());
        var tick = services.Resolve<ModTickSystems>();
        services.StartHostedServices();
        tick.Tick(0.1f, 0.1f);

        var bells = services.Resolve<Bells>();
        Assert.Equal(["Raised", "Check 3", "Ring 6 from 4", "Done 6", "Check -1", "Refused -1 in 9", "Echo 6"], bells.Heard);
        Assert.Equal([DimensionId.Main, new DimensionId(9)], bells.Dimensions);
        Assert.Equal([true, true], bells.Authoring);
        Assert.False(ComponentWriteContext.Current.AutoMarkApiOnWrite);
        Assert.Single(services.ResolveAll<ModSystemBase>().OfType<ServerGameEventSystem>());
    }

    [Fact]
    public void A_local_client_raise_runs_only_apply_and_observe_without_a_send_or_prediction()
    {
        using var services = Create();
        var relay = new FakeRpcClient();
        using var archetypes = new ArchetypeRegistry(new EntityStore(), new FailOnErrorLogger(), [], []);
        archetypes.SetThread(Thread.CurrentThread);
        services.RegisterSingleton<IRpcClient>(relay);
        services.RegisterSingleton(archetypes);
        services.RegisterSingleton<ReceiveSystem>();
        services.RegisterSdk();
        services.RegisterModDeclarations([typeof(LocalBellEvent).Assembly], new FailOnErrorLogger());
        var listener = new Listener();
        services.RegisterSingleton<IGameEventHandlers<LocalBellEvent>>(listener);
        using var mods = new LuaMods();
        mods.Include([typeof(LocalBellEvent).Assembly]);
        using var lua = new LuaMod("Listen", AppContext.BaseDirectory, new LuaTypes([typeof(LocalBellEvent).Assembly]),
            new FailOnErrorLogger(), client: true, mods: mods);
        var type = Assert.Single(mods.GameEvents(), t => t == typeof(LocalBellEvent));
        var handlers = LuaGenerics.RegisterHandlers<Listener>(services, type, lua);
        var hear = lua.RunForTests("return function(bell) heard = bell.Count end")[0];
        handlers.Add(Stage.Observe, hear, null, false);
        services.StartHostedServices();

        var raise = services.Resolve<IClientGameEvents>().Raise(new LocalBellEvent { Count = 7 });

        Assert.Empty(listener.Stages);
        archetypes.SystemRoot.Add(services.Resolve<ReceiveSystem>());
        archetypes.SystemRoot.Update(default);
        Assert.Empty(listener.Stages);
        archetypes.SystemRoot.Add(services.Resolve<ClientGameEventSystem>());
        archetypes.SystemRoot.Update(default);
        Assert.Equal([Stage.Apply, Stage.Observe], listener.Stages);
        Assert.Equal(relay.PlayerId, listener.Context.Origin);
        Assert.True(listener.Context.IsRaisingClient);
        Assert.Equal(7, lua.RunForTests("return heard")[0]);
        Assert.Throws<InvalidOperationException>(() => raise.Predicting(() => Assert.Fail()));
        Assert.Throws<InvalidOperationException>(() => raise.Rollback(() => Assert.Fail()));
        Assert.Equal(0, services.Resolve<PredictedRaiseRegistry>().PendingCount);
        Assert.Equal(0, relay.Sent);
        Assert.Equal(0, relay.Subscriptions);
    }

    [Fact]
    public void A_nested_drain_waits_and_an_exception_leaves_the_following_events_in_order()
    {
        var log = new LevelLogger();
        var queue = new GameEventQueue(log, RpcSide.Client);
        var registry = new GameEventRegistry(queue, [new LocalGameEventRegistration<EchoEvent>(), new LocalGameEventRegistration<LocalBellEvent>()]);
        var listener = new BrokenBells(registry);
        var coordinator = new GameEventCoordinator(queue,
            [new GameEventHandlerSet<EchoEvent>([listener]), new GameEventHandlerSet<LocalBellEvent>([listener])], []);
        listener.Coordinator = coordinator;

        var context = new EventContext(PlayerId.Invalid, true, new EventCancellation(), DimensionId.Invalid);
        registry.Access<LocalBellEvent>().Enqueue(new LocalBellEvent { Count = 3 }, context);
        var echo = registry.Access<EchoEvent>();
        echo.Enqueue(new EchoEvent { Count = 4 }, context);
        coordinator.Drain();
        Assert.Equal(["Bell", "Echo 4", "Echo 3"], listener.Heard);
        Assert.Equal(LogLevel.Error, Assert.Single(log.Entries).Level);

        echo.Enqueue(new EchoEvent { Count = 5 }, context);
        coordinator.Drain();
        Assert.Equal(["Bell", "Echo 4", "Echo 3", "Echo 5"], listener.Heard);
    }

    private sealed class BrokenBells(GameEventRegistry registry) : IGameEventHandlers<LocalBellEvent>, IGameEventHandlers<EchoEvent>
    {
        public string Mod => "Broken bells";
        public IReadOnlyList<string> After => [];
        public List<string> Heard { get; } = [];
        public GameEventCoordinator Coordinator { private get; set; } = null!;

        public void Run(Stage stage, ref LocalBellEvent gameEvent, EventContext context)
        {
            if (stage != Stage.Apply)
                return;
            registry.Access<EchoEvent>().Enqueue(new EchoEvent { Count = gameEvent.Count }, context);
            Coordinator.Drain();
            Heard.Add("Bell");
            throw new InvalidOperationException("Broken bell");
        }

        public void Run(Stage stage, ref EchoEvent gameEvent, EventContext context)
        {
            if (stage == Stage.Observe)
                Heard.Add($"Echo {gameEvent.Count}");
        }
    }

    [Fact]
    public void Events_raised_in_a_client_query_wait_for_receive_and_nested_events_join_the_tail()
    {
        using var services = Create();
        var store = new EntityStore();
        using var archetypes = new ArchetypeRegistry(store, new FailOnErrorLogger(), [], []);
        archetypes.SetThread(Thread.CurrentThread);
        services.RegisterSingleton<IRpcClient>(new FakeRpcClient());
        services.RegisterSingleton(archetypes);
        services.RegisterSingleton<ReceiveSystem>();
        services.RegisterSdk();
        services.RegisterModDeclarations([typeof(LocalBellEvent).Assembly], new FailOnErrorLogger());
        services.RegisterSingleton<Bells>();
        services.RegisterSingleton<IGameEventHandlers<LocalBellEvent>, Generated.LocalBellEventHandlers>();
        services.RegisterSingleton<IGameEventHandlers<EchoEvent>, Generated.EchoEventHandlers>();
        services.StartHostedServices();

        var root = new SystemRoot(store);
        var receive = services.Resolve<ReceiveSystem>();
        using var group = ClientNetworkedStateSynchronizer.CreateReceiveGroup(receive, services.Resolve<ClientGameEventSystem>());
        root.Add(group);
        var events = services.Resolve<IGameEvents>();
        root.Add(new BellQuery(events));
        var entity = store.CreateEntity(new Position());
        var heard = services.Resolve<Bells>().Heard;
        root.Update(default);
        Assert.Empty(heard);

        entity.DeleteEntity();
        receive.Scheduler.Schedule(_ =>
        {
            events.Raise(new EchoEvent { Count = 5 });
            heard.Add("Received");
        });
        root.Update(default);
        Assert.Equal(["Received", "Ring 3 from 1", "Done 3", "Echo 4", "Echo 5", "Echo 3"], heard);
    }

    private sealed class BellQuery(IGameEvents events) : QuerySystem<Position>
    {
        protected override void OnUpdate() => Query.ForEachEntity((ref Position _, Entity _) =>
        {
            events.Raise(new LocalBellEvent { Count = 3 });
            events.Raise(new EchoEvent { Count = 4 });
        });
    }

    private sealed class Listener : IGameEventHandlers<LocalBellEvent>
    {
        public string Mod => "Client";
        public IReadOnlyList<string> After => [];
        public List<Stage> Stages { get; } = [];
        public EventContext Context { get; private set; }

        public void Run(Stage stage, ref LocalBellEvent bell, EventContext context)
        {
            Stages.Add(stage);
            Context = context;
        }
    }
}
