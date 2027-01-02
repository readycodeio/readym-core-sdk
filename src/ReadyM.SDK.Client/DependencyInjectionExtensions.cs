using System.Reflection;
using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Multiplayer.ECS;
using ReadyM.Api.Multiplayer.ECS.Archetypes;
using ReadyM.Api.Multiplayer.RPC;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Archetypes.Core;
using ReadyM.SDK.Client.Entities;
using ReadyM.SDK.Client.Events;
using ReadyM.SDK.Client.Mapping;
using ReadyM.SDK.Client.Metrics;
using ReadyM.SDK.Client.Systems;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Events;
using ReadyM.SDK.Services;
#if NET
using ReadyM.SDK.Chunks;
using ReadyM.SDK.Client.Chunks;
#endif

namespace ReadyM.SDK.Client;

internal static class DependencyInjectionExtensions
{
    /// <summary>Builds the client's entity dispatch and subscribes it; the driver calls it once, before anything creates an entity.</summary>
    public static void StartEntityLifecycle(this IDependencyContainer container)
        => container.Resolve<ClientEntityLifecycle>().Start();

    /// <summary>Registers the game events the assemblies declare, and this side's handlers.</summary>
    // FixMe(2026-12-14-twins-mod-scan): the scan finds each assembly's generated helpers by well-known name. Each mod's
    // entry class scans for itself instead, its own assemblies by default and customizable by the mod.
    public static void RegisterModDeclarations(this IDependencyContainer container, IEnumerable<Assembly> assemblies, ILogger logger)
    {
        var networkedEvents = new NetworkedEventRegistry(logger);
        networkedEvents.DeclareGenerated(assemblies);
        networkedEvents.RegisterAll<ClientGameEventTransport>(container, RpcSide.Client);
    }

    /// <summary>The SDK's own declarations on the client, as ServerSdk.Register makes them on the managed mod side.</summary>
    public static void RegisterSdk(this IDependencyContainer container)
    {
        container.RegisterSingleton<IEntities, ClientEntities>();
        container.RegisterSingleton<ShapeMappingRegistry>();
        container.RegisterSingleton<ClientEntityApi>();
        container.RegisterMapping<IEntityApi, ClientEntityApi>();
        container.RegisterSingleton<EntityHandlerRegistry>();
        container.RegisterSingleton<ClientEntityLifecycle>();
        container.RegisterSingleton<ServiceSwitchboard>();
        container.RegisterSingleton<ServiceSchedule>();
        container.RegisterMapping<IServices, ServiceSwitchboard>();
        container.RegisterSingleton<ModSystemGate>();
        container.RegisterSingleton<ModSystemUpdates>();
        container.RegisterSingleton<INetworkedEventEntityReader, NetworkedEventEntityReader>();
        container.RegisterSingleton<PredictionDeltaHooks>();
        container.RegisterSingleton<GuessedValueRegistry>();
        container.RegisterSingleton<PredictedRaiseRegistry>();
        container.RegisterSingleton<GameEventQueue>(services => new GameEventQueue(services.Resolve<ILogger>(), RpcSide.Client));
        container.RegisterSingleton<ClientGameEventSystem>();
        container.RegisterSingleton<GameEventRegistry>();
        container.RegisterSingleton<GameEventCoordinator>();
        container.RegisterSingleton<ClientGameEvents>();
        container.RegisterMapping<IGameEvents, ClientGameEvents>();
        container.RegisterMapping<IClientGameEvents, ClientGameEvents>();
#pragma warning disable CS0618 // A mod may still ask for them by the former names
        container.RegisterMapping<INetworkedEvents, ClientGameEvents>();
        container.RegisterMapping<IClientNetworkedEvents, ClientGameEvents>();
#pragma warning restore CS0618
        container.RegisterSingleton<IClientMetrics, LiveClientMetrics>();
#if NET
        container.RegisterSingleton<IChunkSource, ClientChunkSource>();
#endif

        // The core shapes, which no mod carries
        GeneratedShapes.RegisterArchetypes(container, typeof(World).Assembly);
        GeneratedShapes.RegisterReplication(container, typeof(World).Assembly);
        {
            // FixMe(2026-12-14-twins-mod-scan): the scan finds each assembly's generated helpers by well-known name. Each mod's
            // entry class scans for itself instead, its own assemblies by default and customizable by the mod.
            GeneratedShapes.RegisterEntityHandlersFixMe(container, typeof(World).Assembly);
        }
    }
}
