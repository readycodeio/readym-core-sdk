using Friflo.Engine.ECS;
using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;
using ReadyM.Api.ECS.Managers;
using CoreHostedService = Microsoft.Extensions.Hosting.IHostedService;
using SdkHostedService = ReadyM.Api.DI.IHostedService;

namespace ReadyM.Api.Tests.DI;

/// <summary>
/// One container, two loops: the core's starts Microsoft's hosted services, the mod side's the SDK's, and each starts
/// its own kind only.
/// </summary>
public class HostedServiceLoopsTests
{
    private readonly TestContainer _container = new();

    public HostedServiceLoopsTests()
    {
        _container.Init();
        _container.RegisterSingleton<ILoggerFactory>(new LoggerFactory([new FailOnErrorLoggerProvider()]));
    }

    /// <summary>One instance behind two registrations, as on the mod side, is started once.</summary>
    [Fact]
    public void The_core_loop_starts_a_core_service_once()
    {
        var core = new CoreService();
        _container.RegisterSingleton(core);
        _container.RegisterSingleton<ICoreApi, CoreService>(core);

        _container.StartCoreHostedServices();

        Assert.Equal(1, core.Starts);
    }

    [Fact]
    public void The_mod_side_loop_does_not_start_a_core_service()
    {
        var core = new CoreService();
        _container.RegisterSingleton(core);

        _container.StartHostedServices();

        Assert.Equal(0, core.Starts);
    }

    [Fact]
    public void The_core_loop_does_not_start_a_mod_side_service()
    {
        var modSide = new ModSideService();
        _container.RegisterSingleton(modSide);

        _container.StartCoreHostedServices();
        Assert.Equal(0, modSide.Starts);

        _container.StartHostedServices();
        Assert.Equal(1, modSide.Starts);
    }

    /// <summary>Core: the core's loop starts it, and the container going away stops it, as before.</summary>
    [Fact]
    public void The_entity_delete_manager_runs_from_the_core_loop_until_the_container_goes()
    {
        var world = new EntityStore();
        var impl = new RecordingDeleteImpl();
        _container.RegisterSingleton(world);
        _container.RegisterSingleton(_ => new EntityDeleteManager(world, [impl]));

        _container.StartHostedServices();
        world.CreateEntity().DeleteEntity();
        Assert.Equal(0, impl.Deletes);

        _container.StartCoreHostedServices();
        world.CreateEntity().DeleteEntity();
        Assert.Equal(1, impl.Deletes);

        _container.Dispose();
        world.CreateEntity().DeleteEntity();
        Assert.Equal(1, impl.Deletes);
    }

    private interface ICoreApi;

    private sealed class CoreService : CoreHostedService, ICoreApi
    {
        public int Starts { get; private set; }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            Starts++;
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class ModSideService : SdkHostedService
    {
        public int Starts { get; private set; }

        public void OnScopeStart() => Starts++;

        public void Dispose()
        {
        }
    }

    private sealed class RecordingDeleteImpl : IEntityDeleteImpl
    {
        public int Deletes { get; private set; }

        public void HandleDelete(Entity entity) => Deletes++;
    }

    private sealed class TestContainer : DependencyContainerBase;
}
