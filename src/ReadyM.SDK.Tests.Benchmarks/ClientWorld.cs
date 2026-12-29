using System.Runtime.Loader;
using Friflo.Engine.ECS;
using ReadyM.Api.DI;
using ReadyM.Api.ECS.Registry;
using ReadyM.Api.ECS.Worlds;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Client.Entities;
using ReadyM.SDK.TestHarness;
using ReadyM.SDK.Client.Mapping;

namespace ReadyM.SDK.Tests.Benchmarks;

/// <summary>A client world as a game's scan and driver set it up, without any entity handlers.</summary>
internal static class ClientWorld
{
    private sealed class Container : DependencyContainerBase;

    /// <summary>The archetype registrations of the shapes of every assembly in the SDK's load context.</summary>
    public static List<IArchetypeRegistration> Archetypes()
    {
        using var container = new Container();
        container.Init();

        foreach (var assembly in AssemblyLoadContext.GetLoadContext(typeof(GeneratedShapes).Assembly)!.Assemblies)
            GeneratedShapes.RegisterArchetypes(container, assembly);

        return [.. container.ResolveAll<IArchetypeRegistration>()];
    }

    /// <summary>An entity api whose creates are dispatched, with no handlers to run.</summary>
    public static ClientEntityApi Api(EntityStore world, ArchetypeRegistry archetypes)
    {
        var api = new ClientEntityApi(world, new FailOnErrorLogger<ClientEntityApi>(), archetypes, archetypes, new ShapeMappingRegistry([], new FailOnErrorLogger()));
        new ClientEntityLifecycle(api, world, new EntityHandlerRegistry([], [], [], new FailOnErrorLogger())).Start();
        return api;
    }
}
