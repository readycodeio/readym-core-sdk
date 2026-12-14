using ReadyM.SDK.Server;
using ReadyM.SDK.Services;

namespace ReadyM.SDK.Tests.Server.Services;

/// <summary>The switches a mod reaches through IServices on the managed mod side, over the services DI built.</summary>
public class ServiceSwitchboardTests
{
    private static ServiceContainer Declared(Journal journal, Warnings warnings)
    {
        var container = new ServiceContainer(journal, warnings);

        ServerSdk.Register(container.Services);
        ServiceRegistrationHelper.Register<Quiet>(container.Services);
        ServiceRegistrationHelper.Register<Kiln>(container.Services);

        return container;
    }

    [Fact]
    public void IServices_is_the_one_switchboard()
    {
        using var container = Declared(new Journal(), new Warnings());

        Assert.Same(container.Services.Resolve<ServiceSwitchboard>(), container.Services.Resolve<IServices>());
    }

    [Fact]
    public void Disable_and_Enable_move_the_switch_and_run_Switched()
    {
        var journal = new Journal();
        using var container = Declared(journal, new Warnings());
        var switches = container.Services.Resolve<IServices>();

        switches.Disable<Quiet>();

        Assert.False(switches.IsEnabled<Quiet>());
        Assert.False(container.Services.Resolve<Quiet>().Switch.On);

        switches.Enable<Quiet>();

        Assert.True(switches.IsEnabled<Quiet>());
        Assert.Equal(["disabled Quiet", "enabled Quiet"], journal.Entries.Where(entry => !entry.StartsWith("built")));
    }

    [Fact]
    public void Switching_twice_warns_and_does_nothing()
    {
        var journal = new Journal();
        var warnings = new Warnings();
        using var container = Declared(journal, warnings);
        var switches = container.Services.Resolve<IServices>();

        switches.Disable<Kiln>();
        switches.Disable<Kiln>();

        Assert.Equal(["disabled Kiln"], journal.Entries.Where(entry => !entry.StartsWith("built")));
        Assert.Single(warnings.Logged);
    }

    [Fact]
    public void A_type_that_is_not_a_registered_service_throws()
    {
        using var container = Declared(new Journal(), new Warnings());

        Assert.Throws<InvalidOperationException>(() => container.Services.Resolve<IServices>().Enable<Anvil>());
    }
}
