using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Multiplayer.ECS;
using ReadyM.Api.Multiplayer.ECS.Archetypes;
using ReadyM.Api.Multiplayer.RPC;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Archetypes.Core;
using ReadyM.SDK.Client.Archetypes;
using ReadyM.SDK.Client.Entities;
using ReadyM.SDK.Client.Events;
using ReadyM.SDK.Client.Mapping;
using ReadyM.SDK.Client.Metrics;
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
    /// <summary>
    /// Register data mappings declared in all loaded mods.
    /// A game calls this once its mods are loaded and before anything reaches a sync point.
    /// </summary>
    /// <returns>How many sets of mappings were collected, which a game can log.</returns>
    /// <remarks>
    /// Collected once, so every mod has to have registered its own by the time this runs. A mod
    /// entered through [ModEntry] registers them in its Register.
    /// </remarks>
    public static int ApplyShapeMappings(this IDependencyContainer container)
    {
        var mappings = new ShapeMappingRegistry();
        var collected = 0;

        foreach (var declared in container.ResolveAll<IShapeMappings>())
        {
            declared.Register(mappings);
            collected++;
        }

        SyncExtensions.Use(mappings);

        return collected;
    }


    public static void RegisterModDeclarations(this IDependencyContainer container)
    {
        ServiceRegistry.RegisterAll(container);
        RpcHandlerRegistry.RegisterAll(container, RpcSide.Client);

        var networkedEvents = container.Resolve<NetworkedEventRegistry>();
        networkedEvents.DeclareGenerated(AppDomain.CurrentDomain.GetAssemblies());
        networkedEvents.RegisterAll(container, RpcSide.Client, new ClientNetworkedEventCoordinatorRegistration());
    }

    public static void RegisterReadyMSdk(this IDependencyContainer container)
    {
        CreateHandlerRegistry.Use(container);

        container.RegisterSingleton<IEntities, ClientEntities>();
        container.RegisterSingleton<IEntityApi, ClientEntityApi>();
        container.RegisterSingleton<RpcEntities>();
        container.RegisterSingleton<NetworkedEventRegistry>();
        container.RegisterSingleton<INetworkedEventEntityReader, NetworkedEventEntityReader>();
        container.RegisterSingleton<PredictionDeltaHooks>();
        container.RegisterSingleton<GuessedValueRegistry>();
        container.RegisterSingleton<PredictedRaiseRegistry>();
        container.RegisterSingleton<ClientNetworkedEvents>();
        container.RegisterMapping<INetworkedEvents, ClientNetworkedEvents>();
        container.RegisterMapping<IClientNetworkedEvents, ClientNetworkedEvents>();
        container.RegisterSingleton<IClientMetrics, LiveClientMetrics>();
#if NET
        container.RegisterSingleton<IChunkSource, ClientChunkSource>();
#endif

        // The core shapes, which no mod carries
        {
            // FixMe(2026-10-19-twins-scan-sdk): Apply fills the SDK's statics for the core shapes. They are registered
            // in the container instead.
            GeneratedShapes.Apply(typeof(World).Assembly);
        }
    }
}