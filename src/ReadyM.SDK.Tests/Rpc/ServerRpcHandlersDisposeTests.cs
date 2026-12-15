using ReadyM.Relay.Server.Sdk.Rpc;

namespace ReadyM.SDK.Tests.Rpc;

/// <summary>
/// A container disposes a service once per registration that owns it. A mod that registers its handlers' instance
/// again under an interface makes that twice, and a server shutting down must not fail on the second.
/// </summary>
public class ServerRpcHandlersDisposeTests
{
    [Fact]
    public void DisposedTwice_ItsHandlersAreRemovedOnce()
    {
        var handlers = new CountingHandlers();
        handlers.OnScopeStart();

        handlers.Dispose();
        handlers.Dispose();

        Assert.Equal(1, handlers.Added);
        Assert.Equal(1, handlers.Removed);
    }

    [Fact]
    public void DisposedWithoutBeingStarted_ItRemovesNothing()
    {
        var handlers = new CountingHandlers();

        handlers.Dispose();

        Assert.Equal(0, handlers.Removed);
    }

    private sealed class CountingHandlers : ServerRpcHandlersBase
    {
        public int Added;
        public int Removed;

        protected override void InitRpc() => Added++;

        // The generated one removes each handler from the relay, which refuses a handler it does not have.
        protected override void DeInitRpc() => Removed++;
    }
}
