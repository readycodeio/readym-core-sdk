using System.Runtime.Loader;
using ReadyM.Api.DI;
using ReadyM.Api.ECS.Registry;
using ReadyM.SDK.Archetypes;

namespace ReadyM.SDK.Tests.Client;

/// <summary>
/// The archetype registrations of the shapes of every assembly in the SDK's load context, as a client's scan registers
/// them.
/// </summary>
internal static class ScannedArchetypes
{
    private sealed class Container : DependencyContainerBase;

    public static List<IArchetypeRegistration> All()
    {
        using var container = new Container();
        container.Init();

        foreach (var assembly in AssemblyLoadContext.GetLoadContext(typeof(GeneratedShapes).Assembly)!.Assemblies)
            GeneratedShapes.RegisterArchetypes(container, assembly);

        return [.. container.ResolveAll<IArchetypeRegistration>()];
    }
}
