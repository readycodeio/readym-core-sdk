using System.ComponentModel;
using ReadyM.Api.DI;
using ReadyM.SDK.Attributes;

namespace ReadyM.SDK.Services;

/// <summary>
/// Called by each [Service]'s generated ServiceRegistration, in the scan. Registers types and, for an update, one
/// declaration instance; DI builds the service once, in Bind step 5, when ModSystemUpdates takes every IService.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class ServiceRegistrationHelper
{
    /// <summary>A [Service] that declared no update.</summary>
    public static void Register<TService>(IDependencyContainer services) where TService : class, IService
    {
        services.RegisterSingleton<TService>();
        services.RegisterMapping<IService, TService>();
    }

    /// <summary>A [Service] that declared an update, and where it runs.</summary>
    public static void RegisterUpdating<TService>(
        IDependencyContainer services,
        int priority = UpdateOrderAttribute.DefaultPriority,
        Type[]? before = null,
        Type[]? after = null)
        where TService : class, IUpdatingService
    {
        Register<TService>(services);
        services.RegisterMapping<IUpdatingService, TService>();
        services.RegisterSingleton<ServiceDeclaration, ServiceDeclaration<TService>>(
            new ServiceDeclaration<TService>(new ServiceOrder(priority, before, after)));
    }

    /// <summary>The service under one more interface, a seeder's, as the same instance.</summary>
    public static void RegisterAs<TService, TRole>(IDependencyContainer services)
        where TService : class, TRole
        where TRole : class
        => services.RegisterMapping<TRole, TService>();
}
