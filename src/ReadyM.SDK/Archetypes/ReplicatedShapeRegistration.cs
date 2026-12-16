using System.ComponentModel;
using System.Reflection;
#if NET
using System.Runtime.Loader;
#endif
using ReadyM.Api.DI;
using ReadyM.Api.ECS.Registry;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.ECS.Registry;
using ReadyM.SDK.Archetypes;

// Public client API that games register by this name, so it keeps the ReadyM.SDK.Client namespace in this assembly.
namespace ReadyM.SDK.Client;

/// <summary>
/// Registers the components the mods' shapes replicate, with their delivery methods, on a game client's networked
/// registry: the generated replication registrations of each assembly in this SDK copy's load context, run on that
/// registry. The ids do not depend on the order, since the registry assigns them by full name when it seals.
/// </summary>
// FixMe(2026-10-19-twins-scan-sdk): the client reaches the generated replication by walking the loaded assemblies. The
// client's own scan registers each assembly's generated registrations in the container, as the server's loader does.
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ReplicatedShapeRegistration : INetworkedComponentRegistration
{
    // Explicit, because the registry type is internal to the multiplayer API and a public method
    // cannot name it. A game registers this type; only the host ever calls it.
    void IComponentRegistrationBase<INetworkedComponentRegistry, INetworkedComponent>.Register(
        INetworkedComponentRegistry registry)
    {
        var collected = new CollectedFixMe<INetworkedComponentRegistration>();

        foreach (var assembly in OwnAssemblies())
            GeneratedShapes.RegisterReplication(collected, assembly);

        foreach (var registration in collected.Registrations)
            registration.Register(registry);
    }

    // This SDK copy's load context only, since a managed reload leaves older copies loaded in contexts of their own
    internal static IEnumerable<Assembly> OwnAssemblies()
    {
#if NET
        var context = AssemblyLoadContext.GetLoadContext(typeof(ReplicatedShapeRegistration).Assembly);
        return (context ?? AssemblyLoadContext.Default).Assemblies;
#else
        return AppDomain.CurrentDomain.GetAssemblies();
#endif
    }

    /// <summary>Takes the registrations of one kind the generated code hands a container, and nothing else.</summary>
    // FixMe(2026-10-19-twins-scan-sdk): collects what the generated helpers hand a container in the client's load-context
    // walk. The client's own scan registers into its container instead, and it goes.
    internal sealed class CollectedFixMe<TRegistration> : IDependencyContainer
    {
        public List<TRegistration> Registrations { get; } = [];

        public void RegisterSingleton<TService>(TService instance, bool replace = false)
        {
            if (instance is not TRegistration registration)
                throw new NotSupportedException(
                    $"Only {typeof(TRegistration).Name}s are collected, not {typeof(TService).FullName}.");

            Registrations.Add(registration);
        }

        public void RegisterSingleton<TService>(bool replace = false) => throw new NotSupportedException();
        public void RegisterSingleton<TService>(Type implementationType, bool replace = false) => throw new NotSupportedException();
        public void RegisterSingleton<TService, TImplementation>(bool replace = false) where TImplementation : TService => throw new NotSupportedException();
        public void RegisterSingleton<TService, TImplementation>(TImplementation instance, bool replace = false) where TImplementation : TService => throw new NotSupportedException();
        public void RegisterMapping<TRole, TService>() where TService : TRole => throw new NotSupportedException();
        public void RegisterSingleton<TService>(Func<IDependencyResolver, TService> factory, bool replace = false) => throw new NotSupportedException();
        public T Resolve<T>() => throw new NotSupportedException();
        public IEnumerable<T> ResolveAll<T>() => throw new NotSupportedException();
    }
}
