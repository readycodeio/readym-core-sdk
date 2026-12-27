using LiteNetLib;
using ReadyM.Api.DI;
using ReadyM.Api.Multiplayer.ECS.Registry;
using ReadyM.Relay.Server.Sdk.Ecs.Components;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.TestHarness;
using ReadyM.SDK.Tests.Client.Fixtures;

namespace ReadyM.SDK.Tests.Client;

/// <summary>
/// What a game client's scan puts on its networked registry for an assembly's shapes: the replicated shape components,
/// each once, with its delivery, and none of the local ones.
/// </summary>
public class ReplicatedShapeRegistrationTests
{
    private sealed class Container : DependencyContainerBase;

    private static ModNetworkedComponentRegistry Scanned()
    {
        using var container = new Container();
        container.Init();
        GeneratedShapes.RegisterReplication(container, typeof(TelemetryComponent).Assembly);

        return new ModNetworkedComponentRegistry(
            [.. container.ResolveAll<INetworkedComponentRegistration>()], new FailOnErrorLogger<ModNetworkedComponentRegistry>(),
            new StubChangeTracking(), new StubInternedStrings(), new FakeNetworkedEntities());
    }

    [Fact]
    public void Each_replicated_shape_component_is_registered_once_with_its_delivery()
    {
        using var networked = Scanned();

        Assert.Single(networked.ComponentTypes, typeof(TelemetryComponent));
        Assert.Single(networked.ComponentTypes, typeof(MotionComponent));
        Assert.Equal(DeliveryMethod.ReliableOrdered, networked.GetNetworkedComponentDeliveryMethod<TelemetryComponent>());
        Assert.Equal(DeliveryMethod.Unreliable, networked.GetNetworkedComponentDeliveryMethod<MotionComponent>());
    }

    [Fact]
    public void A_local_shape_component_is_not_registered()
    {
        using var networked = Scanned();

        Assert.DoesNotContain(typeof(ClimateComponent), networked.ComponentTypes);
        Assert.DoesNotContain(typeof(StationComponent), networked.ComponentTypes);
    }
}
