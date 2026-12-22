using System.Runtime.InteropServices;
using ReadyM.Api.Multiplayer.ConflictResolution;
using ReadyM.Api.Multiplayer.Interop;
using ReadyM.SDK.Server.Events;
using ReadyM.SDK.TestHarness;

namespace ReadyM.SDK.Tests.Server;

public class ModServerEventsBindTests : IDisposable
{
    private readonly FakeRelay _relay = new();
    private readonly List<ServerEventHandlerDelegate> _subscribed = [];
    private readonly List<ServerEventHandlerDelegate> _unsubscribed = [];

    // Rooted for the test's life: the twin holds only their function pointers
    private readonly SubscribeServerEventsDelegate _subscribe;
    private readonly UnsubscribeServerEventsDelegate _unsubscribe;

    public ModServerEventsBindTests()
    {
        _relay.RegisterShapes(typeof(FakeRelay).Assembly);
        _subscribe = _subscribed.Add;
        _unsubscribe = _unsubscribed.Add;
    }

    public void Dispose() => _relay.Dispose();

    private ModServerEvents Build()
        => new(_relay.CreateEntityApi(), new StubNetworkTime(), new StubChangeTracking(), new FailOnErrorLogger());

    private ModServerEvents.NativeBinding Binding => new()
    {
        Subscribe = Marshal.GetFunctionPointerForDelegate(_subscribe),
        Unsubscribe = Marshal.GetFunctionPointerForDelegate(_unsubscribe),
    };

    [Fact]
    public void Building_it_subscribes_nothing()
    {
        using var events = Build();

        Assert.Empty(_subscribed);
    }

    [Fact]
    public void Bind_subscribes_once()
    {
        using var events = Build();

        events.Bind(Binding);

        Assert.Single(_subscribed);
        Assert.Throws<InvalidOperationException>(() => events.Bind(Binding));
        Assert.Single(_subscribed);
    }

    [Fact]
    public void Dispose_unsubscribes_what_Bind_subscribed()
    {
        var events = Build();
        events.Bind(Binding);

        events.Dispose();

        Assert.Single(_unsubscribed);
    }

    [Fact]
    public void Dispose_before_Bind_unsubscribes_nothing()
    {
        var events = Build();

        events.Dispose();

        Assert.Empty(_unsubscribed);
    }

    private sealed class StubNetworkTime : INetworkTime
    {
        public uint GetCurrentTime() => 0;
    }
}
