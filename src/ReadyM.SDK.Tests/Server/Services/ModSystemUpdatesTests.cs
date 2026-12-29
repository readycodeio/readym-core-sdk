using ReadyM.Relay.Server.Sdk.Ecs.Systems;
using ReadyM.SDK.Server;
using ReadyM.SDK.Server.Systems;
using ReadyM.SDK.Services;

namespace ReadyM.SDK.Tests.Server.Services;

/// <summary>The one updater ServerSdk.Register declares, over the updating services the scan registered.</summary>
public class ModSystemUpdatesTests
{
    private static ServiceContainer Declared(Journal journal)
    {
        var container = new ServiceContainer(journal);
        var services = container.Services;

        ServerSdk.Register(services);
        ServiceRegistrationHelper.RegisterUpdating<Forge>(services, priority: 200);
        ServiceRegistrationHelper.RegisterUpdating<Bellows>(services, after: [typeof(Hammer)]);
        ServiceRegistrationHelper.RegisterUpdating<Hammer>(services);
        ServiceRegistrationHelper.Register<Quiet>(services);

        return container;
    }

    [Fact]
    public void The_one_updater_ticks_the_updating_services_in_update_order()
    {
        var journal = new Journal();
        using var container = Declared(journal);

        var updater = Assert.IsType<ModSystemUpdates>(Assert.Single(container.Services.ResolveAll<ModSystemBase>()));
        updater.Update(0.1f, 0.1f);

        Assert.Equal(["updated Hammer", "updated Bellows", "updated Forge"], journal.Entries.Where(entry => entry.StartsWith("updated")));
        Assert.Contains("built Quiet", journal.Entries);
    }

    [Fact]
    public void Equal_priorities_tick_in_registration_order()
    {
        var journal = new Journal();
        using var container = new ServiceContainer(journal);
        var services = container.Services;

        // Not in name order, so what follows is registration order
        ServerSdk.Register(services);
        ServiceRegistrationHelper.RegisterUpdating<Hammer>(services);
        ServiceRegistrationHelper.RegisterUpdating<Forge>(services);
        ServiceRegistrationHelper.RegisterUpdating<Bellows>(services);

        Assert.Single(services.ResolveAll<ModSystemBase>()).Update(0.1f, 0.1f);

        Assert.Equal(["updated Hammer", "updated Forge", "updated Bellows"], journal.Entries.Where(entry => entry.StartsWith("updated")));
    }

    [Fact]
    public void Each_container_has_its_own_updater()
    {
        using var first = Declared(new Journal());
        using var second = Declared(new Journal());

        Assert.NotSame(
            Assert.Single(first.Services.ResolveAll<ModSystemBase>()),
            Assert.Single(second.Services.ResolveAll<ModSystemBase>()));
    }

    [Fact]
    public void A_cycle_fails_after_all_mods_have_initialized()
    {
        using var container = new ServiceContainer(new Journal());
        var services = container.Services;

        ServerSdk.Register(services);
        ServiceRegistrationHelper.RegisterUpdating<Forge>(services, before: [typeof(Hammer)]);
        ServiceRegistrationHelper.RegisterUpdating<Hammer>(services, before: [typeof(Forge)]);

        Assert.Single(services.ResolveAll<ModSystemBase>());
        Assert.Throws<ServiceOrderException>(() => services.Resolve<ServiceSchedule>().SealStartup());
    }

    [Fact]
    public void An_updating_service_without_a_declaration_fails_naming_it()
    {
        using var container = new ServiceContainer(new Journal());
        var services = container.Services;

        ServerSdk.Register(services);
        ServiceRegistrationHelper.Register<Hammer>(services);
        services.RegisterMapping<IUpdatingService, Hammer>();

        var thrown = Assert.Throws<InvalidOperationException>(() => services.ResolveAll<ModSystemBase>().ToList());

        Assert.Contains(typeof(Hammer).FullName!, thrown.Message);
    }
}
