using System.Runtime.CompilerServices;
using ReadyM.Api.DI;
using ReadyM.Relay.Server.Sdk.Ecs.Systems;
using ReadyM.Relay.Server.Sdk.Ecs.Components;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Entities;
using ReadyM.Api.Multiplayer.RPC;
using ReadyM.SDK.Server.Systems;
using ReadyM.SDK.Services;

namespace ReadyM.SDK.Server;

/// <summary>What the SDK needs in place before any server-side mod runs.</summary>
internal static class ServerSdk
{
    private static readonly ConditionalWeakTable<IDependencyContainer, object> Bootstrapped = new();

    /// <summary>The SDK's own declarations on the managed mod side, made first in the scan. Types only.</summary>
    public static void Register(IDependencyContainer services)
    {
        services.RegisterSingleton<ServiceSwitchboard>();
        services.RegisterMapping<IServices, ServiceSwitchboard>();

        // Ticks the updating services, before any mod's system
        services.RegisterSingleton<ModSystemBase, ModSystemUpdates>();

        // Starts the services, as the scan's first hosted service
        services.RegisterSingleton<IHostedService, ServiceStarter>();
    }

    /// <summary>The services and registries a mod resolves out of, done once for the container they share.</summary>
    public static void Use(IDependencyContainer services)
    {
        if (Bootstrapped.TryGetValue(services, out _))
            return;

        Bootstrapped.Add(services, new object());

        CreateHandlerRegistry.Use(services);

        var api = services.Resolve<IEntityApi>();

        ExtensionNativeInit.Use(api);
        ExtensionNativeDelete.Use(api);

        RpcHandlerRegistry.RegisterAll(services, RpcSide.Server);

        services.RegisterSingleton<SDK.Events.INetworkedEventEntityReader, SDK.Events.NetworkedEventEntityReader>();
        services.RegisterSingleton<Events.ServerNetworkedEventScopes>();
        services.RegisterSingleton<Events.ServerNetworkedEventPolicy>();
        services.RegisterSingleton<Events.ServerNetworkedEventSender>();
        services.RegisterSingleton<SDK.Events.INetworkedEvents, Events.ServerNetworkedEvents>();
        services.RegisterSingleton<SDK.Events.NetworkedEventRegistry>();

        var networkedEvents = services.Resolve<SDK.Events.NetworkedEventRegistry>();
        networkedEvents.DeclareGenerated(AppDomain.CurrentDomain.GetAssemblies());
        networkedEvents.RegisterAll(services, RpcSide.Server, new Events.ServerNetworkedEventCoordinatorRegistration());
        
        // Replicated shapes first: anything registered before them on one side and not the other moves their ids.
        // FixMe(2026-10-18-twins-archetypes): the shapes register and take their tags on the host after Store sealed. They
        // become registrations Store receives before it seals, and this goes.
        if (api is Entities.ServerEntityApi server)
        {
            server.RegisterReplicatedShapes();
            server.ApplyDeclaredTags();
        }
    }
}
