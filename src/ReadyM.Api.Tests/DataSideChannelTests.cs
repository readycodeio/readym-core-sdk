using ReadyM.Api.ECS.Registry;
using ReadyM.Api.Helpers;
using ReadyM.Api.Mapping;
using ReadyM.Api.Tests.TestEvents;

namespace ReadyM.Api.Tests;

public class DataSideChannelTests
{
    private sealed class Events : INativeComponentRegistration
    {
        public void Register(INativeComponentRegistry registry)
        {
            registry.RegisterComponent<OtherNativeEventData>();
            registry.RegisterComponent<NativeEventData>();
        }
    }

    private static NativeComponentRegistry Registry() => new([new Events()]);

    // The ids the C++ side sets as T::Id: each event's place in full name order, whatever order it was registered in
    private const int NativeEventDataId = 0;
    private const int OtherNativeEventDataId = 1;

    [Fact]
    public void A_native_scope_uses_the_index_the_native_side_is_handed()
    {
        var registry = Registry();
        var channel = new DataSideChannel(registry);

        // The entries GetNativeComponentEntry hands the C++ side, by id
        Assert.Equal(typeof(NativeEventData), registry.GetComponentTypes()[NativeEventDataId]);
        Assert.Equal(typeof(OtherNativeEventData), registry.GetComponentTypes()[OtherNativeEventDataId]);

        using (channel.PushScope<PropagatingToEcsScope<NativeEventData>>())
        {
            Assert.True(channel.HasData(PropagationDirection.ToEcs, NativeEventDataId));
            Assert.False(channel.HasData(PropagationDirection.ToEcs, OtherNativeEventDataId));
        }

        using (channel.PushScope<PropagatingToEcsScope<OtherNativeEventData>>())
            Assert.True(channel.HasData(PropagationDirection.ToEcs, OtherNativeEventDataId));
    }

    /// <summary>As a component, an event is the native side's once the registry holds it.</summary>
    [Fact]
    public void A_scope_of_an_event_the_registry_does_not_hold_stays_on_the_managed_side()
    {
        var channel = new DataSideChannel(new NativeComponentRegistry([]));

        using (channel.PushScope<PropagatingToEcsScope<NativeEventData>>())
        {
            Assert.True(channel.HasData<PropagatingToEcsScope<NativeEventData>>());
            Assert.False(channel.HasData(PropagationDirection.ToEcs, NativeEventDataId));
        }

        Assert.False(channel.HasData<PropagatingToEcsScope<NativeEventData>>());
    }

    [Fact]
    public void HandlesPushingManagedEcsEventScope()
    {
        var channel = new DataSideChannel(Registry());
        using (channel.PushScope<PropagatingToEcsScope<ManagedEventData>>())
        {
            Assert.True(channel.HasData<PropagatingToEcsScope<ManagedEventData>>());
            Assert.False(channel.HasData<PropagatingToGameScope<ManagedEventData>>());
        }

        Assert.False(channel.HasData<PropagatingToEcsScope<ManagedEventData>>());
        Assert.False(channel.HasData<PropagatingToGameScope<ManagedEventData>>());
    }

    [Fact]
    public void HandlesPushingManagedGameEventScope()
    {
        var channel = new DataSideChannel(Registry());
        using (channel.PushScope<PropagatingToGameScope<ManagedEventData>>())
        {
            Assert.True(channel.HasData<PropagatingToGameScope<ManagedEventData>>());
            Assert.False(channel.HasData<PropagatingToEcsScope<ManagedEventData>>());
        }

        Assert.False(channel.HasData<PropagatingToGameScope<ManagedEventData>>());
        Assert.False(channel.HasData<PropagatingToEcsScope<ManagedEventData>>());
    }

    [Fact]
    public void HandlesPushingNestedManagedEventScopes()
    {
        var channel = new DataSideChannel(Registry());

        Assert.False(channel.HasData<PropagatingToEcsScope<ManagedEventData>>());
        Assert.False(channel.HasData<PropagatingToGameScope<ManagedEventData>>());
        Assert.False(channel.HasData<PropagatingToEcsScope<AnotherManagedEventData>>());
        Assert.False(channel.HasData<PropagatingToGameScope<AnotherManagedEventData>>());

        using (channel.PushScope<PropagatingToEcsScope<ManagedEventData>>())
        {
            Assert.True(channel.HasData<PropagatingToEcsScope<ManagedEventData>>());
            Assert.False(channel.HasData<PropagatingToGameScope<ManagedEventData>>());
            Assert.False(channel.HasData<PropagatingToEcsScope<AnotherManagedEventData>>());
            Assert.False(channel.HasData<PropagatingToGameScope<AnotherManagedEventData>>());

            using (channel.PushScope<PropagatingToGameScope<AnotherManagedEventData>>())
            {
                Assert.True(channel.HasData<PropagatingToEcsScope<ManagedEventData>>());
                Assert.False(channel.HasData<PropagatingToGameScope<ManagedEventData>>());
                Assert.False(channel.HasData<PropagatingToEcsScope<AnotherManagedEventData>>());
                Assert.True(channel.HasData<PropagatingToGameScope<AnotherManagedEventData>>());
            }

            Assert.True(channel.HasData<PropagatingToEcsScope<ManagedEventData>>());
            Assert.False(channel.HasData<PropagatingToGameScope<ManagedEventData>>());
            Assert.False(channel.HasData<PropagatingToEcsScope<AnotherManagedEventData>>());
            Assert.False(channel.HasData<PropagatingToGameScope<AnotherManagedEventData>>());
        }

        Assert.False(channel.HasData<PropagatingToEcsScope<ManagedEventData>>());
        Assert.False(channel.HasData<PropagatingToGameScope<ManagedEventData>>());
        Assert.False(channel.HasData<PropagatingToEcsScope<AnotherManagedEventData>>());
        Assert.False(channel.HasData<PropagatingToGameScope<AnotherManagedEventData>>());
    }

    [Fact]
    public void HandlesPushingNativeScopes()
    {
        var channel = new DataSideChannel(Registry());

        using (channel.PushScope(PropagationDirection.ToEcs, NativeEventDataId))
        {
            Assert.True(channel.HasData(PropagationDirection.ToEcs, NativeEventDataId));
            Assert.True(channel.HasData<PropagatingToEcsScope<NativeEventData>>());
        }

        Assert.False(channel.HasData(PropagationDirection.ToEcs, NativeEventDataId));
        Assert.False(channel.HasData<PropagatingToEcsScope<NativeEventData>>());
    }

    [Fact]
    public void HandlesPushingNativeScopesAsManaged()
    {
        var channel = new DataSideChannel(Registry());

        using (channel.PushScope<PropagatingToGameScope<NativeEventData>>())
        {
            Assert.True(channel.HasData(PropagationDirection.ToGame, NativeEventDataId));
            Assert.True(channel.HasData<PropagatingToGameScope<NativeEventData>>());
        }

        Assert.False(channel.HasData(PropagationDirection.ToGame, NativeEventDataId));
        Assert.False(channel.HasData<PropagatingToGameScope<NativeEventData>>());
    }
}