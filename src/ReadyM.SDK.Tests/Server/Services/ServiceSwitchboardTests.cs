using ReadyM.Relay.Server.Sdk.Ecs.Systems;
using ReadyM.SDK.Server;
using ReadyM.SDK.Services;

namespace ReadyM.SDK.Tests.Server.Services;

/// <summary>
/// IServices on the managed mod side records requests, and ModSystemUpdates' switch phase applies them at the start of
/// each frame: enables, then disables, each pass draining in request order.
/// </summary>
public class ServiceSwitchboardTests
{
    private sealed class Server : IDisposable
    {
        private readonly ServiceContainer _container;

        public Server()
        {
            _container = new ServiceContainer(Journal, Warnings);
            var services = _container.Services;

            ServerSdk.Register(services);
            ServiceRegistrationHelper.Register<Quiet>(services);
            ServiceRegistrationHelper.Register<Kiln>(services);
            ServiceRegistrationHelper.Register<Anvil>(services);
            ServiceRegistrationHelper.Register<Chain>(services);
            ServiceRegistrationHelper.Register<Lever>(services);

            Updater = Assert.Single(services.ResolveAll<ModSystemBase>());
            Switches = services.Resolve<IServices>();
        }

        public Journal Journal { get; } = new();

        public Warnings Warnings { get; } = new();

        public ModSystemBase Updater { get; }

        public IServices Switches { get; }

        public T Get<T>() => _container.Services.Resolve<T>();

        /// <summary>One frame; returns what it switched.</summary>
        public List<string> Frame()
        {
            var before = Journal.Entries.Count;
            Updater.Update(0.1f, 0.1f);
            return Journal.Entries.Skip(before).ToList();
        }

        public void Dispose() => _container.Dispose();
    }

    [Fact]
    public void IServices_is_the_one_switchboard()
    {
        using var server = new Server();

        Assert.Same(server.Get<ServiceSwitchboard>(), server.Switches);
    }

    [Fact]
    public void A_request_changes_nothing_until_the_switch_phase()
    {
        using var server = new Server();

        server.Switches.Disable<Quiet>();

        Assert.True(server.Switches.IsEnabled<Quiet>());
        Assert.True(server.Get<Quiet>().Switch.On);

        Assert.Equal(["disabled Quiet"], server.Frame());
        Assert.False(server.Switches.IsEnabled<Quiet>());
        Assert.False(server.Get<Quiet>().Switch.On);
    }

    [Fact]
    public void Opposite_requests_cancel()
    {
        using var server = new Server();

        server.Switches.Disable<Quiet>();
        server.Switches.Enable<Quiet>();

        Assert.Empty(server.Frame());
        Assert.Empty(server.Warnings.Logged);
        Assert.True(server.Switches.IsEnabled<Quiet>());
    }

    [Fact]
    public void A_repeat_warns_and_does_nothing()
    {
        using var server = new Server();

        server.Switches.Enable<Quiet>();
        server.Switches.Disable<Quiet>();
        server.Switches.Disable<Quiet>();

        Assert.Equal(2, server.Warnings.Logged.Count);
        Assert.Equal(["disabled Quiet"], server.Frame());
    }

    [Fact]
    public void Enables_run_before_disables()
    {
        using var server = new Server();
        server.Switches.Disable<Kiln>();
        server.Frame();

        server.Switches.Disable<Quiet>();
        server.Switches.Enable<Kiln>();

        Assert.Equal(["enabled Kiln", "disabled Quiet"], server.Frame());
    }

    [Fact]
    public void Each_pass_switches_in_request_order()
    {
        using var server = new Server();

        server.Switches.Disable<Kiln>();
        server.Switches.Disable<Quiet>();
        server.Switches.Disable<Anvil>();

        Assert.Equal(["disabled Kiln", "disabled Quiet", "disabled Anvil"], server.Frame());
    }

    [Fact]
    public void An_OnEnabled_that_enables_another_runs_it_in_the_same_pass()
    {
        using var server = new Server();
        server.Switches.Disable<Chain>();
        server.Switches.Disable<Quiet>();
        server.Frame();

        server.Switches.Enable<Chain>();

        Assert.Equal(["enabled Chain", "enabled Quiet"], server.Frame());
    }

    [Fact]
    public void An_OnEnabled_that_disables_lands_in_the_same_frames_disable_pass()
    {
        using var server = new Server();
        server.Switches.Disable<Lever>();
        server.Switches.Disable<Kiln>();
        server.Frame();

        server.Switches.Enable<Lever>();
        server.Switches.Enable<Kiln>();

        Assert.Equal(["enabled Lever", "enabled Kiln", "disabled Anvil"], server.Frame());
    }

    [Fact]
    public void An_OnDisabled_that_enables_waits_for_the_next_frame()
    {
        using var server = new Server();
        server.Switches.Disable<Kiln>();
        server.Frame();

        server.Switches.Disable<Chain>();

        Assert.Equal(["disabled Chain"], server.Frame());
        Assert.Equal(["enabled Kiln"], server.Frame());
    }

    [Fact]
    public void A_type_that_is_not_a_registered_service_is_logged_and_dropped()
    {
        using var server = new Server();

        server.Switches.Disable<Orchard>();

        Assert.Empty(server.Frame());
        Assert.Contains(server.Warnings.Logged, warning => warning.Contains(nameof(Orchard)));
    }
}
