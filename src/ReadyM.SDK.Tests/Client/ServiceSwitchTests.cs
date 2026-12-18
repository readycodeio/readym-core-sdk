using ReadyM.SDK.Services;
using ReadyM.SDK.TestHarness;
using ReadyM.SDK.Tests.Client.Fixtures;

namespace ReadyM.SDK.Tests.Client;

/// <summary>
/// Switching a service off and on again while the game runs, which a mod asks for through IServices, the client's
/// switch phase applies at the start of the next frame, and a service sees through its own OnEnabled and OnDisabled.
/// </summary>
public class ServiceSwitchTests : ClientSdkTest
{
    private IServices Services => Container.Resolve<IServices>();

    private void StartServices() => new ServiceStarter(Container.ResolveAll<IService>(), new FailOnErrorLogger()).OnScopeStart();

    [Fact]
    public void A_service_starts_enabled()
    {
        Assert.True(Container.Resolve<Lanterns>().Enabled);
        Assert.True(Services.IsEnabled<Lanterns>());
    }

    [Fact]
    public void A_request_changes_nothing_until_the_next_frame()
    {
        Services.Disable<Lanterns>();

        Assert.True(Container.Resolve<Lanterns>().Enabled);
    }

    [Fact]
    public void A_disabled_service_stops_updating()
    {
        var lanterns = Container.Resolve<Lanterns>();
        Frame();

        Services.Disable<Lanterns>();
        Frame();

        Assert.Equal(1, lanterns.Ticks);
        Assert.False(lanterns.Enabled);
    }

    [Fact]
    public void Enabling_it_again_puts_it_back_in_the_loop()
    {
        var lanterns = Container.Resolve<Lanterns>();

        Services.Disable<Lanterns>();
        Frame();
        Services.Enable<Lanterns>();
        Frame();

        Assert.Equal(1, lanterns.Ticks);
    }

    /// <summary>The clock stops with it, so a service reads when it last ran rather than how long it was off.</summary>
    [Fact]
    public void A_disabled_service_is_not_handed_the_clock()
    {
        var recording = Container.Resolve<Recording>();
        Frame(elapsed: 1f);

        Services.Disable<Recording>();
        Frame(elapsed: 99f);

        Assert.Equal(1f, recording.Last.Elapsed);
    }

    [Fact]
    public void OnDisabled_runs_as_it_leaves_the_loop()
    {
        Services.Disable<Lanterns>();
        Frame();

        Assert.Equal(1, Container.Resolve<Lanterns>().Disables);
    }

    /// <summary>The first one is the game starting it, which is why it is already one before anything asks.</summary>
    [Fact]
    public void OnEnabled_runs_once_at_startup_and_again_on_every_enable()
    {
        StartServices();
        var lanterns = Container.Resolve<Lanterns>();
        Assert.Equal(1, lanterns.Enables);

        Services.Disable<Lanterns>();
        Frame();
        Services.Enable<Lanterns>();
        Frame();

        Assert.Equal(2, lanterns.Enables);
    }

    /// <summary>Set up first, told it is about to run second. A service reads its own state in OnEnabled.</summary>
    [Fact]
    public void Start_runs_before_the_first_OnEnabled()
    {
        StartServices();

        Assert.Equal(["Start", "OnEnabled"], Container.Resolve<Opening>().Order);
    }

    /// <summary>
    /// Which is the only way to do it: Enabled has no setter, so nothing can move the switch while leaving OnDisabled
    /// unrun. The request lands in the next frame's switch phase.
    /// </summary>
    [Fact]
    public void A_service_switches_itself_off_through_the_same_door()
    {
        var curfew = Container.Resolve<Curfew>();

        Frame();
        Frame();
        Frame();

        Assert.Equal(1, curfew.Ticks);
        Assert.Equal(1, curfew.Disables);
    }

    /// <summary>
    /// A service with nothing to update still carries the switch, since holding one instance of something is reason
    /// enough to declare it and reason enough to switch it off.
    /// </summary>
    [Fact]
    public void A_service_with_nothing_to_update_still_carries_the_switch()
    {
        Services.Disable<Settings>();
        Frame();

        Assert.False(Container.Resolve<Settings>().Enabled);
    }

    /// <summary>Disabling one says nothing about the next, which is what makes this usable across mods.</summary>
    [Fact]
    public void Switching_one_off_leaves_the_others_running()
    {
        Services.Disable<Lanterns>();
        Frame();

        Assert.Equal(0, Container.Resolve<Lanterns>().Ticks);
        Assert.Equal(1, Container.Resolve<Counting>().Ticks);
    }
}
