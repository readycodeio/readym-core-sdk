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
            registry.RegisterComponent<OtherNativeEvent>();
            registry.RegisterComponent<NativeEvent>();
        }
    }

    private static NativeComponentRegistry Registry() => new([new Events()]);

    // The ids the C++ side sets as T::Id: each event's place in full name order, whatever order it was registered in
    private const int NativeEventId = 0;
    private const int OtherNativeEventId = 1;

    [Fact]
    public void A_native_scope_uses_the_index_the_native_side_is_handed()
    {
        var registry = Registry();
        var channel = new DataSideChannel(registry);

        // The entries GetNativeComponentEntry hands the C++ side, by id
        Assert.Equal(typeof(NativeEvent), registry.GetComponentTypes()[NativeEventId]);
        Assert.Equal(typeof(OtherNativeEvent), registry.GetComponentTypes()[OtherNativeEventId]);

        using (channel.PushScope<PropagatingToEcsScope<NativeEvent>>())
        {
            Assert.True(channel.HasData(PropagationDirection.ToEcs, NativeEventId));
            Assert.False(channel.HasData(PropagationDirection.ToEcs, OtherNativeEventId));
        }

        using (channel.PushScope<PropagatingToEcsScope<OtherNativeEvent>>())
            Assert.True(channel.HasData(PropagationDirection.ToEcs, OtherNativeEventId));
    }

    /// <summary>As a component, an event is the native side's once the registry holds it.</summary>
    [Fact]
    public void A_scope_of_an_event_the_registry_does_not_hold_stays_on_the_managed_side()
    {
        var channel = new DataSideChannel(new NativeComponentRegistry([]));

        using (channel.PushScope<PropagatingToEcsScope<NativeEvent>>())
        {
            Assert.True(channel.HasData<PropagatingToEcsScope<NativeEvent>>());
            Assert.False(channel.HasData(PropagationDirection.ToEcs, NativeEventId));
        }

        Assert.False(channel.HasData<PropagatingToEcsScope<NativeEvent>>());
    }

    [Fact]
    public void HandlesPushingManagedEcsEventScope()
    {
        var channel = new DataSideChannel(Registry());
        using (channel.PushScope<PropagatingToEcsScope<ManagedEvent>>())
        {
            Assert.True(channel.HasData<PropagatingToEcsScope<ManagedEvent>>());
            Assert.False(channel.HasData<PropagatingToGameScope<ManagedEvent>>());
        }

        Assert.False(channel.HasData<PropagatingToEcsScope<ManagedEvent>>());
        Assert.False(channel.HasData<PropagatingToGameScope<ManagedEvent>>());
    }

    [Fact]
    public void HandlesPushingManagedGameEventScope()
    {
        var channel = new DataSideChannel(Registry());
        using (channel.PushScope<PropagatingToGameScope<ManagedEvent>>())
        {
            Assert.True(channel.HasData<PropagatingToGameScope<ManagedEvent>>());
            Assert.False(channel.HasData<PropagatingToEcsScope<ManagedEvent>>());
        }

        Assert.False(channel.HasData<PropagatingToGameScope<ManagedEvent>>());
        Assert.False(channel.HasData<PropagatingToEcsScope<ManagedEvent>>());
    }

    [Fact]
    public void HandlesPushingNestedManagedEventScopes()
    {
        var channel = new DataSideChannel(Registry());

        Assert.False(channel.HasData<PropagatingToEcsScope<ManagedEvent>>());
        Assert.False(channel.HasData<PropagatingToGameScope<ManagedEvent>>());
        Assert.False(channel.HasData<PropagatingToEcsScope<AnotherManagedEvent>>());
        Assert.False(channel.HasData<PropagatingToGameScope<AnotherManagedEvent>>());

        using (channel.PushScope<PropagatingToEcsScope<ManagedEvent>>())
        {
            Assert.True(channel.HasData<PropagatingToEcsScope<ManagedEvent>>());
            Assert.False(channel.HasData<PropagatingToGameScope<ManagedEvent>>());
            Assert.False(channel.HasData<PropagatingToEcsScope<AnotherManagedEvent>>());
            Assert.False(channel.HasData<PropagatingToGameScope<AnotherManagedEvent>>());

            using (channel.PushScope<PropagatingToGameScope<AnotherManagedEvent>>())
            {
                Assert.True(channel.HasData<PropagatingToEcsScope<ManagedEvent>>());
                Assert.False(channel.HasData<PropagatingToGameScope<ManagedEvent>>());
                Assert.False(channel.HasData<PropagatingToEcsScope<AnotherManagedEvent>>());
                Assert.True(channel.HasData<PropagatingToGameScope<AnotherManagedEvent>>());
            }

            Assert.True(channel.HasData<PropagatingToEcsScope<ManagedEvent>>());
            Assert.False(channel.HasData<PropagatingToGameScope<ManagedEvent>>());
            Assert.False(channel.HasData<PropagatingToEcsScope<AnotherManagedEvent>>());
            Assert.False(channel.HasData<PropagatingToGameScope<AnotherManagedEvent>>());
        }

        Assert.False(channel.HasData<PropagatingToEcsScope<ManagedEvent>>());
        Assert.False(channel.HasData<PropagatingToGameScope<ManagedEvent>>());
        Assert.False(channel.HasData<PropagatingToEcsScope<AnotherManagedEvent>>());
        Assert.False(channel.HasData<PropagatingToGameScope<AnotherManagedEvent>>());
    }

    [Fact]
    public void HandlesPushingNativeScopes()
    {
        var channel = new DataSideChannel(Registry());

        using (channel.PushScope(PropagationDirection.ToEcs, NativeEventId))
        {
            Assert.True(channel.HasData(PropagationDirection.ToEcs, NativeEventId));
            Assert.True(channel.HasData<PropagatingToEcsScope<NativeEvent>>());
        }

        Assert.False(channel.HasData(PropagationDirection.ToEcs, NativeEventId));
        Assert.False(channel.HasData<PropagatingToEcsScope<NativeEvent>>());
    }

    [Fact]
    public void HandlesPushingNativeScopesAsManaged()
    {
        var channel = new DataSideChannel(Registry());

        using (channel.PushScope<PropagatingToGameScope<NativeEvent>>())
        {
            Assert.True(channel.HasData(PropagationDirection.ToGame, NativeEventId));
            Assert.True(channel.HasData<PropagatingToGameScope<NativeEvent>>());
        }

        Assert.False(channel.HasData(PropagationDirection.ToGame, NativeEventId));
        Assert.False(channel.HasData<PropagatingToGameScope<NativeEvent>>());
    }
}