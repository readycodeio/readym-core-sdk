using ReadyM.Api.DI;
using ReadyM.SDK.Server;
using ReadyM.SDK.Server.Seeding;
using ReadyM.SDK.Services;
using ReadyM.SDK.TestHarness;

namespace ReadyM.SDK.Tests.Server.Services;

/// <summary>
/// The scan only declares; building the one ServiceStarter builds every [Service], once, and starting it starts the ones
/// that declared a Start.
/// </summary>
public class ServiceStarterTests
{
    private static ServiceContainer Declared(Journal journal)
    {
        var container = new ServiceContainer(journal);
        var services = container.Services;

        // Not in name order, so what follows is registration order
        ServerSdk.Register(services);
        ServiceRegistrationHelper.Register<Kiln>(services);
        ServiceRegistrationHelper.Register<Quiet>(services);
        ServiceRegistrationHelper.Register<Orchard>(services);
        ServiceRegistrationHelper.RegisterAs<Orchard, IAreaSeeder>(services);
        ServiceRegistrationHelper.RegisterAs<Orchard, ICellSeeder>(services);
        ServiceRegistrationHelper.Register<Anvil>(services);

        return container;
    }

    [Fact]
    public void Registering_builds_nothing()
    {
        var journal = new Journal();

        using var _ = Declared(journal);

        Assert.Empty(journal.Entries);
    }

    [Fact]
    public void Building_the_starter_builds_each_service_once_the_same_instance_under_every_type()
    {
        var journal = new Journal();
        using var container = Declared(journal);
        var services = container.Services;

        Assert.IsType<ServiceStarter>(Assert.Single(services.ResolveAll<IHostedService>()));

        Assert.Equal(["built Kiln", "built Quiet", "built Orchard", "built Anvil"], journal.Entries);

        var orchard = services.Resolve<Orchard>();
        Assert.Same(orchard, services.ResolveAll<IService>().OfType<Orchard>().Single());
        Assert.Same(orchard, Assert.Single(services.ResolveAll<IAreaSeeder>()));
        Assert.Same(orchard, Assert.Single(services.ResolveAll<ICellSeeder>()));
        Assert.Equal(4, journal.Entries.Count);
    }

    [Fact]
    public void Starting_starts_each_started_service_once_in_registration_order()
    {
        var journal = new Journal();
        using var container = Declared(journal);

        container.StartHostedServices();

        Assert.Equal(["started Kiln", "started Anvil"], journal.Entries.Where(entry => entry.StartsWith("started")));
    }

    [Fact]
    public void Stopping_runs_each_stop_once_in_reverse_start_order_whatever_one_of_them_throws()
    {
        var journal = new Journal();
        var log = new ErrorRecordingLogger();
        var container = new ServiceContainer(journal, log);
        ServerSdk.Register(container.Services);
        ServiceRegistrationHelper.Register<Kiln>(container.Services);
        ServiceRegistrationHelper.Register<Bucket>(container.Services);
        ServiceRegistrationHelper.Register<Anvil>(container.Services);
        container.StartHostedServices();

        container.Resolve<ServiceStarter>().Stop();
        container.Dispose();

        Assert.Equal(["stopped Anvil", "stopped Bucket", "stopped Kiln"], journal.Entries.Where(entry => entry.StartsWith("stopped")));
        var error = Assert.Single(log.Errors);
        Assert.Contains($"{typeof(Bucket).FullName}.Stop of mod 'ReadyM.SDK.Tests'", error);
        Assert.Equal("the bucket leaks", Assert.Single(log.Exceptions)!.Message);
    }
}
