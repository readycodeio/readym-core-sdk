using ReadyM.SDK.Archetypes;
using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;
using ReadyM.SDK.Services;
using ReadyM.SDK.TestHarness;
using ReadyM.SDK.Tests.Client.Fixtures;

namespace ReadyM.SDK.Tests.Client;

/// <summary>
/// A [Service] is started when the host says its game is up, which is its own moment and later
/// than the container being filled. It is stopped when the host says so too, before the container goes.
/// </summary>
public class ServiceLifetimeTests
{
    [Fact]
    public void Start_runs_when_the_game_says_it_is_ready()
    {
        using var container = Started();

        Assert.Equal(1, container.Resolve<Bookends>().Started);
        Assert.True(container.Resolve<StartOnly>().Started);
    }

    /// <summary>Filling a container is not a game being ready, and only the game decides that.</summary>
    /// <remarks>
    /// A host builds its container long before its game is up. Started with it, a service reaching
    /// for the game in its Start finds nothing bound, which is what this separation is for.
    /// </remarks>
    [Fact]
    public void Nothing_is_started_by_the_container_alone()
    {
        using var container = Filled();

        container.StartHostedServices();

        Assert.Equal(0, container.Resolve<Bookends>().Started);
    }

    /// <summary>A host says it once, but says it on a container, and a process may hold more than one.</summary>
    [Fact]
    public void Saying_it_twice_starts_each_service_once()
    {
        using var container = Started();

        new ServiceStarter(container.ResolveAll<IService>(), new FailOnErrorLogger()).OnScopeStart();

        Assert.Equal(1, container.Resolve<Bookends>().Started);
    }

    /// <summary>Nothing has stopped yet, which is the half of the pair a test can easily get wrong.</summary>
    [Fact]
    public void Stop_does_not_run_on_the_way_up()
    {
        using var container = Started();

        Assert.Equal(0, container.Resolve<Bookends>().Stopped);
    }

    [Fact]
    public void Stop_runs_once_and_not_again_when_the_container_goes()
    {
        var container = Started();
        var bookends = container.Resolve<Bookends>();

        new ServiceStarter(container.ResolveAll<IService>(), new FailOnErrorLogger()).Stop();
        Assert.Equal(1, bookends.Stopped);

        container.Dispose();
        Assert.Equal(1, bookends.Stopped);
    }

    /// <summary>
    /// A mod registers its RPC handlers again as the API they implement. Started once per registration, they
    /// subscribed to their messages twice, and the second subscription broke every message after the first.
    /// </summary>
    [Fact]
    public void One_instance_behind_two_registrations_starts_once()
    {
        using var container = Filled();
        var hosted = new Hosted();

        container.RegisterSingleton(hosted);
        container.RegisterSingleton<IHostedApi, Hosted>(hosted);
        container.StartHostedServices();

        Assert.Equal(1, hosted.Starts);
    }

    private interface IHostedApi;

    private sealed class Hosted : IHostedService, IHostedApi
    {
        public int Starts { get; private set; }

        public void OnScopeStart() => Starts++;

        public void Dispose()
        {
        }
    }

    private static Container Started()
    {
        var container = Filled();

        container.StartHostedServices();
        new ServiceStarter(container.ResolveAll<IService>(), new FailOnErrorLogger()).OnScopeStart();

        return container;
    }

    private static Container Filled()
    {
        var container = new Container();

        container.Init();
        container.RegisterSingleton<ILoggerFactory>(new LoggerFactory([new FailOnErrorLoggerProvider()]));
        container.RegisterSingleton<ILogger>(new FailOnErrorLogger());

        // The services these tests are about, as their generated registrations put them in the scan's container
        Bookends.ServiceRegistration.Register(container);
        StartOnly.ServiceRegistration.Register(container);

        return container;
    }

    private sealed class Container : DependencyContainerBase;
}
