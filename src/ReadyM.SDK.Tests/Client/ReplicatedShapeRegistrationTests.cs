using Microsoft.Extensions.Logging.Abstractions;
using System.Runtime.Loader;
using LiteNetLib;
using ReadyM.Relay.Server.Sdk.Ecs.Components;
using ReadyM.SDK.Client;
using ReadyM.SDK.Tests.Client.Fixtures;

namespace ReadyM.SDK.Tests.Client;

/// <summary>
/// The registration a game client puts on its networked registry: the replicated shape components of every assembly in
/// the SDK's own load context, each once, with its delivery, and none of the local ones.
/// </summary>
public class ReplicatedShapeRegistrationTests
{
    [Fact]
    public void Each_replicated_shape_component_is_registered_once_with_its_delivery()
    {
        using var networked = new ModNetworkedComponentRegistry([new ReplicatedShapeRegistration()], NullLogger<ModNetworkedComponentRegistry>.Instance);

        Assert.Single(networked.ComponentTypes, typeof(TelemetryComponent));
        Assert.Single(networked.ComponentTypes, typeof(MotionComponent));
        Assert.Equal(DeliveryMethod.ReliableOrdered, networked.GetNetworkedComponentDeliveryMethod<TelemetryComponent>());
        Assert.Equal(DeliveryMethod.Unreliable, networked.GetNetworkedComponentDeliveryMethod<MotionComponent>());
    }

    [Fact]
    public void A_local_shape_component_is_not_registered()
    {
        using var networked = new ModNetworkedComponentRegistry([new ReplicatedShapeRegistration()], NullLogger<ModNetworkedComponentRegistry>.Instance);

        Assert.DoesNotContain(typeof(ClimateComponent), networked.ComponentTypes);
        Assert.DoesNotContain(typeof(StationComponent), networked.ComponentTypes);
    }
}

/// <summary>
/// What a managed reload leaves behind: an older copy of a mod assembly, with the same components, in another load
/// context. Alone, since other tests walk every loaded assembly, and the copy is unloaded before the test returns.
/// </summary>
[Collection(nameof(ReplicatedShapeRegistrationReloadTests))]
public class ReplicatedShapeRegistrationReloadTests
{
    private const string ReplicationHelper = "ReadyM.SDK.Generated.GeneratedReplicationRegistrationHelper";

    [CollectionDefinition(nameof(ReplicatedShapeRegistrationReloadTests), DisableParallelization = true)]
    public class Alone;

    [Fact]
    public void A_copy_loaded_in_another_load_context_is_not_walked()
    {
        var unloaded = LoadCopyAndCheck();

        for (var attempt = 0; attempt < 20 && unloaded.IsAlive; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(unloaded.IsAlive);
    }

    // Not inlined, so nothing in the caller's frame keeps the copy loaded
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference LoadCopyAndCheck()
    {
        var context = new AssemblyLoadContext(nameof(ReplicatedShapeRegistrationReloadTests), isCollectible: true);

        try
        {
            var copy = context.LoadFromAssemblyPath(typeof(Station).Assembly.Location);

            Assert.NotSame(typeof(Station).Assembly, copy);
            Assert.NotNull(copy.GetType(ReplicationHelper));
            Assert.Contains(copy, AppDomain.CurrentDomain.GetAssemblies());

            Assert.DoesNotContain(copy, ReplicatedShapeRegistration.OwnAssemblies());

            // Walking the copy too would register TelemetryComponent's full name twice, which throws
            using var networked = new ModNetworkedComponentRegistry([new ReplicatedShapeRegistration()], NullLogger<ModNetworkedComponentRegistry>.Instance);
            Assert.Single(networked.ComponentTypes, component => component.FullName == typeof(TelemetryComponent).FullName);
        }
        finally
        {
            context.Unload();
        }

        return new WeakReference(context);
    }
}
