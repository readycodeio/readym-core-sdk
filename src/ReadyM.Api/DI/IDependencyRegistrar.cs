using System;
using DryIoc;

namespace ReadyM.Api.DI;

/// <summary>The registering half of a container: an entry's Register gets only this.</summary>
/// <remarks>
/// Registrations are additive by default, so several mods can each contribute an
/// implementation of the same service and all of them are returned by
/// <see cref="IDependencyResolver.ResolveAll{T}"/>. Pass <c>replace: true</c> to take over a service
/// another mod or the SDK already registered, which drops every existing
/// registration of that service type.
/// </remarks>
public interface IDependencyRegistrar
{
    void RegisterSingleton<TService>(bool replace = false);
    void RegisterSingleton<TService>(TService instance, bool replace = false);
    void RegisterSingleton<TService>(Type implementationType, bool replace = false);
    void RegisterSingleton<TService, TImplementation>(bool replace = false) where TImplementation : TService;
    void RegisterSingleton<TService, TImplementation>(TImplementation instance, bool replace = false) where TImplementation : TService;

    /// <summary>
    /// <typeparamref name="TRole"/> resolves to <typeparamref name="TService"/>'s registration, so a service registered
    /// under several types is one instance, built when first resolved under any of them. Appended like every
    /// registration, so <see cref="IDependencyResolver.ResolveAll{T}"/> of <typeparamref name="TRole"/> keeps registration order.
    /// </summary>
    void RegisterMapping<TRole, TService>() where TService : TRole;

    /// <summary>A singleton DI builds by running the factory when it first builds the type, never at registration.</summary>
    void RegisterSingleton<TService>(Func<IDependencyResolver, TService> factory, bool replace = false);

    /// <summary>A singleton DI builds by constructor injection and hands to lateBind before anyone receives it.</summary>
    void RegisterLateBound<TService>(Action<TService, IResolverContext> lateBind) where TService : class;
}
