using Microsoft.Extensions.Logging;
using ReadyM.SDK.Services;
using ReadyM.SDK.Tests.Server.Services;

namespace ReadyM.SDK.Tests.Client;

/// <summary>
/// The client's switch phase, as the server's: at the start of each frame enables run, then disables, each pass draining
/// in request order.
/// </summary>
public class ServiceSwitchPhaseTests : ClientSdkTest
{
    private readonly Journal _journal = new();

    private readonly Warnings _warnings = new();

    public ServiceSwitchPhaseTests()
    {
        Container.RegisterSingleton(_journal);
        Container.RegisterSingleton<ILogger>(_warnings, replace: true);
        ServiceRegistrationHelper.Register<Quiet>(Container);
        ServiceRegistrationHelper.Register<Kiln>(Container);
        ServiceRegistrationHelper.Register<Anvil>(Container);
        ServiceRegistrationHelper.Register<Chain>(Container);
        ServiceRegistrationHelper.Register<Lever>(Container);
    }

    private IServices Switches => Container.Resolve<IServices>();

    /// <summary>One frame; returns what it switched.</summary>
    private List<string> Switched()
    {
        Frame();
        var switched = _journal.Entries.Where(entry => !entry.StartsWith("built ")).ToList();
        _journal.Entries.Clear();
        return switched;
    }

    [Fact]
    public void Enables_run_before_disables()
    {
        Switches.Disable<Kiln>();
        Switched();

        Switches.Disable<Quiet>();
        Switches.Enable<Kiln>();

        Assert.Equal(["enabled Kiln", "disabled Quiet"], Switched());
    }

    [Fact]
    public void Each_pass_switches_in_request_order()
    {
        Switches.Disable<Kiln>();
        Switches.Disable<Quiet>();
        Switches.Disable<Anvil>();

        Assert.Equal(["disabled Kiln", "disabled Quiet", "disabled Anvil"], Switched());
    }

    [Fact]
    public void An_OnEnabled_that_enables_another_runs_it_in_the_same_pass()
    {
        Switches.Disable<Chain>();
        Switches.Disable<Quiet>();
        Switched();

        Switches.Enable<Chain>();

        Assert.Equal(["enabled Chain", "enabled Quiet"], Switched());
    }

    [Fact]
    public void An_OnEnabled_that_disables_lands_in_the_same_frames_disable_pass()
    {
        Switches.Disable<Lever>();
        Switches.Disable<Kiln>();
        Switched();

        Switches.Enable<Lever>();
        Switches.Enable<Kiln>();

        Assert.Equal(["enabled Lever", "enabled Kiln", "disabled Anvil"], Switched());
    }

    [Fact]
    public void An_OnDisabled_that_enables_waits_for_the_next_frame()
    {
        Switches.Disable<Kiln>();
        Switched();

        Switches.Disable<Chain>();

        Assert.Equal(["disabled Chain"], Switched());
        Assert.Equal(["enabled Kiln"], Switched());
    }

    [Fact]
    public void A_type_that_is_not_a_registered_service_is_logged_and_dropped()
    {
        Switches.Disable<Orchard>();

        Assert.Empty(Switched());
        Assert.Contains(_warnings.Logged, warning => warning.Contains(nameof(Orchard)));
    }
}
