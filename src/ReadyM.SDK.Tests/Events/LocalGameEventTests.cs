using Friflo.Engine.ECS;
using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.Client;
using ReadyM.SDK.Attributes;
using ReadyM.SDK.Client;
using ReadyM.SDK.Client.Events;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Events;
using ReadyM.SDK.Lua;
using ReadyM.SDK.Server;
using ReadyM.SDK.Server.Events;
using ReadyM.SDK.TestHarness;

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

    [EventHandler(Stage.Validate)]
    public void Check(in LocalBellEvent bell, EventContext context)
    {
        Heard.Add($"Check {bell.Count}");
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
        events.RaiseIn(DimensionId.Main, new LocalBellEvent { Count = -1 });

        Assert.Equal(["Check 3", "Ring 6 from 4", "Echo 6", "Check -1"], services.Resolve<Bells>().Heard);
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
