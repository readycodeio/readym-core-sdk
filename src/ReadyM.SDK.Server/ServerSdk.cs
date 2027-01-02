using System.Reflection;
using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;
using ReadyM.Api.Multiplayer.ECS;
using ReadyM.Relay.Server.Sdk.Ecs.Systems;
using ReadyM.Relay.Server.Sdk.Interop;
using ReadyM.Relay.Server.Sdk.Ecs.Components;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Archetypes.Core;
using ReadyM.SDK.Entities;
using ReadyM.Api.Multiplayer.RPC;
using ReadyM.SDK.Server.Entities;
using ReadyM.SDK.Server.Systems;
using ReadyM.SDK.Services;

namespace ReadyM.SDK.Server;

/// <summary>What the SDK needs in place before any server-side mod runs.</summary>
internal static class ServerSdk
{
    /// <summary>The SDK's own declarations on the managed mod side, made first in the scan. Types only.</summary>
    public static void Register(IDependencyContainer services)
    {
        // The entity handlers and native inits, and what runs them as the AOT side creates and deletes entities
        services.RegisterSingleton<EntityHandlerRegistry>();
        services.RegisterSingleton<IComponentsById, EcsComponentsById>();
        services.RegisterSingleton<ServerEntityLifecycle>();

        services.RegisterSingleton<ServiceSwitchboard>();
        services.RegisterSingleton<ServiceSchedule>();
        services.RegisterMapping<IServices, ServiceSwitchboard>();

        // Ticks the updating services, before any mod's system
        services.RegisterSingleton<ModSystemBase, ModSystemUpdates>();

        // Bind every game event coordinator before starting mod services.
        services.RegisterSingleton<GameEventQueue>();
        services.RegisterSingleton<SDK.Events.GameEventRoutes>();
        services.RegisterSingleton<SDK.Events.GameEventStartup>();
        services.RegisterSingleton<ServiceStarter>();
        services.RegisterMapping<IHostedService, ServiceStarter>();

        // What the services' updates cost, which the server reads
        services.RegisterSingleton<ModTimingsBoard>();

        // The core shapes (World, Area, Cell, Dimension, Player), which no mod carries
        GeneratedShapes.Register(services, typeof(World).Assembly);
        {
            // FixMe(2026-12-14-twins-mod-scan): the scan finds each assembly's generated helpers by well-known name. Each mod's
            // entry class scans for itself instead, its own assemblies by default and customizable by the mod.
            GeneratedShapes.RegisterEntityHandlersFixMe(services, typeof(World).Assembly);
        }

        // The game event services
        services.RegisterSingleton<SDK.Events.INetworkedEventEntityReader, SDK.Events.NetworkedEventEntityReader>();
        services.RegisterSingleton<Events.ServerEventScopes>();
        services.RegisterSingleton<Events.ServerNetworkedEventPolicy>();
        services.RegisterSingleton<Events.ServerNetworkedEventSender>();
        services.RegisterSingleton<Events.ServerGameEvents>();
        services.RegisterMapping<SDK.Events.IGameEvents, Events.ServerGameEvents>();
        services.RegisterMapping<Events.IServerGameEvents, Events.ServerGameEvents>();
#pragma warning disable CS0618 // A mod may still ask for them by the former names
        services.RegisterMapping<SDK.Events.INetworkedEvents, Events.ServerGameEvents>();
        services.RegisterMapping<Events.IServerNetworkedEvents, Events.ServerGameEvents>();
#pragma warning restore CS0618
    }

    /// <summary>
    /// The game events and handlers the walked assemblies declare, the ones the client collects from: one
    /// coordinator per event, and this side's handlers.
    /// </summary>
    // FixMe(2026-12-14-twins-mod-scan): the scan finds each assembly's generated helpers by well-known name. Each mod's
    // entry class scans for itself instead, its own assemblies by default and customizable by the mod.
    public static void RegisterModDeclarations(IDependencyContainer services, IEnumerable<Assembly> assemblies, ILogger logger)
    {
        var networkedEvents = new SDK.Events.NetworkedEventRegistry(logger);
        networkedEvents.DeclareGenerated(assemblies);
        networkedEvents.RegisterAll(services, RpcSide.Server, new Events.ServerNetworkedEventCoordinatorRegistration());

        // After the mod entries have registered their systems, still inside server authoring.
        services.RegisterSingleton<ModSystemBase, ServerGameEventSystem>();
    }
}
