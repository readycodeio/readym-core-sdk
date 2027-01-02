using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;
using ReadyM.Api.ECS.Registry;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Helpers;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.ECS;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.ECS.Managers;
using ReadyM.Api.Multiplayer.ECS.Systems;
using ReadyM.Api.Multiplayer.ECS.Values;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Client;
using ReadyM.SDK.Client.Entities;
using ReadyM.SDK.Client.Mapping;
using ReadyM.SDK.Client.Systems;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Events;
using ReadyM.SDK.TestHarness;
using ReadyM.SDK.Tests.Client;

namespace ReadyM.SDK.Tests.Rpc;

/// <summary>A world with networked entities, for both ends of a message in one test. The test's thread is its ECS thread.</summary>
internal sealed class SharedWorld : IDisposable
{
    private readonly TestContainer _container = new();
    private readonly ArchetypeRegistry _archetypes;
    private readonly SystemRoot _frames;
    private readonly ReceiveSystem _receive;

    public SharedWorld()
    {
        var store = new EntityStore();
        _archetypes = new ArchetypeRegistry(store, new FailOnErrorLogger(), ScannedArchetypes.All(), []);
        _archetypes.SetThread(Thread.CurrentThread);

        _container.Init();
        _container.RegisterSingleton<ILoggerFactory>(new LoggerFactory([new FailOnErrorLoggerProvider()]));
        _container.RegisterSingleton<ILogger>(new FailOnErrorLogger());
        _container.RegisterSingleton(store);
        _container.RegisterSingleton(_archetypes);
        _container.RegisterSingleton<IArchetypeNames>(_archetypes);
        _container.RegisterSingleton<IPlayerIdProvider>(new LocalPlayer());
        _container.RegisterSingleton<INetworkedEntityManager, NetworkedEntityManager>();
        GeneratedShapes.RegisterEntityHandlersFixMe(_container, typeof(SharedWorld).Assembly);
        GeneratedShapes.RegisterServicesFixMe(_container, typeof(SharedWorld).Assembly);
        _container.RegisterSingleton<EntityHandlerRegistry>();
        _container.RegisterSingleton<ClientEntityLifecycle>();
        _container.RegisterSingleton<ShapeMappingRegistry>();
        _container.RegisterSingleton<ClientEntityApi>();
        _container.RegisterMapping<IEntityApi, ClientEntityApi>();
        _container.RegisterSingleton<IEntities, ClientEntities>();
        _container.StartEntityLifecycle();

        Entities = _container.Resolve<IEntities>();
        Networked = _container.Resolve<INetworkedEntityManager>();
        Api = _container.Resolve<IEntityApi>();
        _receive = new ReceiveSystem(Log);
        _frames = new SystemRoot(store);
        _frames.Add(_receive);
    }

    public void Dispose()
    {
        _container.Dispose();
        _archetypes.Dispose();
    }

    public LevelLogger Log { get; } = new();

    public ArchetypeRegistry Archetypes => _archetypes;

    public void AddEvents(GameEventCoordinator events) => _frames.Add(new ClientGameEventSystem(events));

    public IEntities Entities { get; }

    public INetworkedEntityManager Networked { get; }

    public IEntityApi Api { get; }

    public PendingActionScheduler<CommandBufferSynced> Ecs => _receive.Scheduler;

    /// <summary>Runs what arrived.</summary>
    public void Tick() => _frames.Update(default);

    public NetworkId NetIdOf<T>(in T shape) where T : struct, IArchetypeQueryable
        => EntityHandle.Of(shape).GetComponent<MetadataComponent>().NetId;

    private sealed class LocalPlayer : IPlayerIdProvider
    {
        public PlayerId? PlayerId { get; } = new(7);
    }

    private sealed class TestContainer : DependencyContainerBase;
}

/// <summary>Keeps everything logged, with its level.</summary>
internal sealed class LevelLogger : ILogger
{
    public List<(LogLevel Level, string Message)> Entries { get; } = [];

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        => Entries.Add((logLevel, formatter(state, exception)));
}
