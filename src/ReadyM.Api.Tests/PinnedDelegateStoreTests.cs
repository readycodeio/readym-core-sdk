using System.Runtime.CompilerServices;
using ReadyM.Api.Interop;
using ReadyM.Api.Tests.Async;

namespace ReadyM.Api.Tests;

public class PinnedDelegateStoreTests
{
    private delegate void Callback();

    private static void Target()
    {
    }

    [Fact]
    public void ADelegateEqualToOneAlreadyPinnedStaysAlive()
    {
        using var store = new PinnedDelegateStore(new FailOnErrorLogger());
        store.PinDelegate(new Callback(Target));

        var second = PinAnother(store);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.True(second.TryGetTarget(out _), "The second delegate was collected although it was pinned");
    }

    [Fact]
    public void Pinning_or_unpinning_after_dispose_throws()
    {
        var store = new PinnedDelegateStore(new FailOnErrorLogger());
        store.Dispose();

        Assert.Throws<ObjectDisposedException>(() => store.PinDelegate(new Callback(Target)));
        Assert.Throws<ObjectDisposedException>(() => store.UnpinDelegate(new Callback(Target)));
    }

    // Outside the test method, so no local of the test keeps the delegate alive.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<Callback> PinAnother(PinnedDelegateStore store)
    {
        var callback = new Callback(Target);
        store.PinDelegate(callback);
        return new WeakReference<Callback>(callback);
    }
}
