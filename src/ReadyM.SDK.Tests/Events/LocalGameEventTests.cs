using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;
using ReadyM.Api.ECS.Systems;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.Client;
using ReadyM.Api.Multiplayer.ECS;
using ReadyM.Api.Multiplayer.ECS.Systems;
using ReadyM.SDK.Attributes;
using ReadyM.SDK.Client;
using ReadyM.SDK.Client.Events;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Events;
using ReadyM.SDK.Lua;
using ReadyM.SDK.Server;
using ReadyM.SDK.Server.Dimensions;
using ReadyM.SDK.Server.Events;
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

    [EventHandler(Stage.Validate)]
    public void Check(in LocalBellEvent bell, EventContext context)
    {
        Heard.Add($"Check {bell.Count}");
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

    private sealed class Container : DependencyContainerBase;

    private static Container Create()
    {
        var services = new Container();
        services.Init();
        services.RegisterSingleton<ILoggerFactory>(new LoggerFactory([new FailOnErrorLoggerProvider()]));
        services.RegisterSingleton<ILogger>(new FailOnErrorLogger());
        return services;
    }

    [Fact]
    public void A_generated_server_handler_can_raise_another_event_after_duplicate_scans()
    {
        using var relay = new FakeRelay();
        relay.RegisterShapes(typeof(FakeRelay).Assembly);
        using var services = Create();
        services.RegisterSingleton<IEntityApi>(relay.CreateEntityApi());
        ServerSdk.Register(services);
        services.RegisterSingleton<Bells>();
        var assembly = typeof(LocalBellEvent).Assembly;
        ServerSdk.RegisterModDeclarations(services, [assembly], new FailOnErrorLogger());
        ServerSdk.RegisterModDeclarations(services, [assembly], new FailOnErrorLogger());
        services.StartHostedServices();

        var events = services.Resolve<IServerGameEvents>();
        events.RaiseAs(new PlayerId(4), new LocalBellEvent { Count = 3 });
        events.RaiseIn(new DimensionId(9), new LocalBellEvent { Count = -1 });

        var bells = services.Resolve<Bells>();
        Assert.Empty(bells.Heard);
        services.Resolve<GameEventQueue>().Drain();
        Assert.Equal(["Check 3", "Ring 6 from 4", "Done 6", "Check -1", "Refused -1 in 9", "Echo 6"], bells.Heard);
        Assert.Equal([DimensionId.Main, new DimensionId(9)], bells.Dimensions);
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
        services.Resolve<GameEventQueue>().Drain();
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
        var queue = new GameEventQueue(log);
        var heard = new List<string>();
        var echo = queue.Bind<EchoEvent>(item => heard.Add($"Echo {item.Count}"));
        var bell = queue.Bind<LocalBellEvent>(item =>
        {
            echo(new EchoEvent { Count = item.Count });
            queue.Drain();
            heard.Add("Bell");
            throw new InvalidOperationException("Broken bell");
        });

        bell(new LocalBellEvent { Count = 3 });
        echo(new EchoEvent { Count = 4 });
        queue.Drain();
        Assert.Equal(["Bell", "Echo 4", "Echo 3"], heard);
        Assert.Equal(LogLevel.Error, Assert.Single(log.Entries).Level);

        echo(new EchoEvent { Count = 5 });
        queue.Drain();
        Assert.Equal(["Bell", "Echo 4", "Echo 3", "Echo 5"], heard);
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
        using var group = new SchedulerSystemGroup("Receive", receive);
        root.Add(group);
        group.Add(receive);
        root.Add(new BellQuery(services.Resolve<IGameEvents>()));
        var entity = store.CreateEntity(new Position());
        var heard = services.Resolve<Bells>().Heard;
        root.Update(default);
        Assert.Empty(heard);

        entity.DeleteEntity();
        root.Update(default);
        Assert.Equal(["Ring 3 from 1", "Done 3", "Echo 4", "Echo 3"], heard);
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
