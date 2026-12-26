using ReadyM.Api.DI;
using ReadyM.Relay.Server.Sdk.Ecs.Systems;
using ReadyM.Relay.Server.Sdk.Interop;
using ReadyM.Relay.Server.Sdk.Ecs.Components;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Archetypes.Core;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Server.Entities;
using ReadyM.SDK.Server.Systems;
using ReadyM.SDK.Services;

namespace ReadyM.SDK.Server;

/// <summary>What the SDK needs in place before any server-side mod runs.</summary>
internal static class ServerSdk
{
    /// <summary>The SDK's own declarations on the managed mod side, made before the scan. Nothing is built.</summary>
    public static void Register(IDependencyContainer services)
    {
        // The entity handlers and native inits, and what runs them as the AOT side creates and deletes entities
        services.RegisterSingleton<EntityHandlerRegistry>();
        services.RegisterSingleton<IComponentsById, EcsComponentsById>();
        services.RegisterSingleton<ServerEntityLifecycle>();

        services.RegisterSingleton<ServiceSwitchboard>();
        services.RegisterMapping<IServices, ServiceSwitchboard>();

        // Ticks the updating services, before any mod's system
        services.RegisterSingleton<ModSystemBase, ModSystemUpdates>();

        // Starts the services, as the scan's first hosted service
        services.RegisterSingleton<IHostedService, ServiceStarter>();

        // What the services' updates cost, which the server reads
        services.RegisterSingleton<ModTimingsBoard>();

        // The core shapes (World, Area, Cell, Dimension, Player), which no mod carries
        GeneratedShapes.Register(services, typeof(World).Assembly);
        GeneratedShapes.RegisterNetworkedEvents(services, typeof(World).Assembly);
        {
            // FixMe(2026-12-14-twins-mod-scan): the scan finds each assembly's generated helpers by well-known name. Each mod's
            // entry class scans for itself instead, its own assemblies by default and customizable by the mod.
            GeneratedShapes.RegisterEntityHandlersFixMe(services, typeof(World).Assembly);
        }

        // The networked event services
        services.RegisterSingleton<SDK.Events.INetworkedEventEntityReader, SDK.Events.NetworkedEventEntityReader>();
        services.RegisterSingleton<Events.ServerNetworkedEventScopes>();
        services.RegisterSingleton<Events.ServerNetworkedEventPolicy>();
        services.RegisterSingleton<Events.ServerNetworkedEventSender>();
        services.RegisterSingleton<Events.ServerNetworkedEvents>();
        services.RegisterMapping<SDK.Events.INetworkedEvents, Events.ServerNetworkedEvents>();
        services.RegisterMapping<Events.IServerNetworkedEvents, Events.ServerNetworkedEvents>();
        services.RegisterSingleton<Events.ModNetworkedEventRegistry>();
        services.RegisterMapping<SDK.Events.Registry.INetworkedEventRegistry, Events.ModNetworkedEventRegistry>();
        services.RegisterSingleton<SDK.Events.Registry.NetworkedEventHandlerRegistry>();
        services.RegisterSingleton<Events.ServerNetworkedEventSynchronizer>();
    }
}
