using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using DryIoc;
using Microsoft.Extensions.Logging;

namespace ReadyM.Api.DI;

internal abstract class DependencyContainerBase : IDependencyContainer, IDisposable
{
    protected internal IContainer Container { get; private set; } = new Container(rules =>
        rules.With(FactoryMethod.ConstructorWithResolvableArguments)
            .WithDefaultReuse(Reuse.Singleton)
            .WithDefaultIfAlreadyRegistered(IfAlreadyRegistered.AppendNewImplementation)
            .WithUseInterpretation()
    );

    public virtual void Init()
    {
        Container.RegisterInstance(Container);
        Container.RegisterInstance<IDependencyContainer>(this);
        Container.Register(typeof(ILogger<>), typeof(Logger<>), ifAlreadyRegistered: IfAlreadyRegistered.Replace);
    }

    public virtual void Dispose()
    {
        GC.SuppressFinalize(this);
        Container.Dispose();
    }

    public void RegisterSingleton<TService, TImplementation>(TImplementation instance, bool replace = false) where TImplementation : TService
        => Container.RegisterInstance<TService>(instance, RegistrationMode(replace));

    public T Resolve<T>() => Container.Resolve<T>();
    public IEnumerable<T> ResolveAll<T>() => Container.ResolveMany<T>();

    public void RegisterSingleton<T>(bool replace = false) => Container.Register<T>(ifAlreadyRegistered: RegistrationMode(replace));
    public void RegisterSingleton<T>(T instance, bool replace = false) => Container.RegisterInstance(instance, RegistrationMode(replace));

    public void RegisterSingleton<TService>(Type type, bool replace = false) => Container.Register(typeof(TService), type, ifAlreadyRegistered: RegistrationMode(replace));

    public void RegisterSingleton<TService, TImplementation>(bool replace = false) where TImplementation : TService
        => Container.Register<TService, TImplementation>(ifAlreadyRegistered: RegistrationMode(replace));

    // Builds nothing: DryIoc points the role at the service's own factory
    public void RegisterMapping<TRole, TService>() where TService : TRole
        => Container.RegisterMapping<TRole, TService>();

    // DryIoc runs the factory when it builds the singleton, handing it this container's resolving half
    public void RegisterSingleton<TService>(Func<IDependencyResolver, TService> factory, bool replace = false)
        => Container.RegisterDelegate<TService>(_ => factory(this), Reuse.Singleton, ifAlreadyRegistered: RegistrationMode(replace));
    // The types registered late-bound, so a second registration of one adds no second initializer
    private readonly HashSet<Type> _lateBound = [];

    // DryIoc builds the service by constructor injection and runs lateBind on it before returning it to anyone, whatever service type it is resolved as; lateBind only assigns singletons, so running it again under another service type changes nothing; a second registration of the type keeps the first lateBind
    public void RegisterLateBound<TService>(Action<TService, IResolverContext> lateBind) where TService : class
    {
        if (!_lateBound.Add(typeof(TService)))
            return;

        Container.Register<TService>(Reuse.Singleton);
        Container.RegisterInitializer<object>(
            (service, resolver) => lateBind((TService)service, resolver),
            request => request.ImplementationType == typeof(TService));
    }

    // null defers to the container rules, which append rather than replace
    private static IfAlreadyRegistered? RegistrationMode(bool replace)
        => replace ? IfAlreadyRegistered.Replace : null;

    /// <summary>Starts the mod side's hosted services, the SDK's <see cref="IHostedService"/>.</summary>
    public void StartHostedServices()
        => StartEach<IHostedService>(service => service.OnScopeStart());

    /// <summary>
    /// Starts the core's hosted services, Microsoft's <see cref="Microsoft.Extensions.Hosting.IHostedService"/>, as the
    /// relay core's host starts its own. The container disposes them; nothing calls their StopAsync.
    /// </summary>
    public void StartCoreHostedServices()
        => StartEach<Microsoft.Extensions.Hosting.IHostedService>(service => service.StartAsync(CancellationToken.None).GetAwaiter().GetResult());

    private void StartEach<TService>(Action<TService> start)
    {
        Container = Container.WithNoMoreRegistrationAllowed();

        var logger = Container.Resolve<ILogger<DependencyContainerBase>>();

        var hostedServices = Container.GetServiceRegistrations()
            .Where(r => typeof(TService).IsAssignableFrom(r.Factory.ImplementationType ?? r.ServiceType))
            .Where(r => r.Factory.Reuse is null or SingletonReuse)
            .OrderBy(r => r.FactoryRegistrationOrder)
            .GroupBy(r => r.FactoryRegistrationOrder, (_, r) => r.First());

        // One instance can sit behind several registrations, as a mod's RPC handlers do when it also registers them as
        // the API they implement. Started twice, they would subscribe to their messages twice.
        var started = new List<TService>();

        foreach (var r in hostedServices)
        {
            var service = (TService)Container.Resolve(r.ServiceType, r.OptionalServiceKey);

            if (started.Any(other => ReferenceEquals(other, service)))
                continue;

            started.Add(service);
            start(service);
            logger.LogDebug("Started hosted service: {ServiceType}", r.ServiceType.FullName);
        }
    }
}