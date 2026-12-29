using ReadyM.Api.Multiplayer.Client;
using ReadyM.Api.Multiplayer.RPC;
using ReadyM.SDK.Client.Relay;
using ReadyM.SDK.Client.Relay.Host;
using ReadyM.SDK.Client.Relay.Utilities;
using ReadyM.SDK.TestHarness;

namespace ReadyM.SDK.Tests.Client;

public class RelayClientServiceTests
{
    [Fact]
    public void StopReturnsWhileTheClientLoopIsWaiting()
    {
        // The wait ignores the stop token, so the loop sees the stop only when the wait ends, after Stop has begun.
        var client = new RelayClient("localhost", 1, new RelayConnectionOptions(), new NetworkSessionStats("test", 0),
            new RpcOffsetProvider(), _ => Task.Delay(200), new FailOnErrorLogger(), false);
        var service = new RelayClientService(client, new FailOnErrorLogger());
        service.Start();
        Thread.Sleep(50);

        var stop = Task.Run(service.Stop);

        Assert.True(stop.Wait(TimeSpan.FromSeconds(5)), "Stop did not return");
    }

    /// <summary>The loop uses its scheduler on every pass, so it alone may say when that is over.</summary>
    [Fact]
    public void StoppingTheClientWhileItsLoopRunsIsNoErrorAndNobodyWaitsForTheLoopAfterItEnded()
    {
        var client = new RelayClient("localhost", 1, new RelayConnectionOptions(), new NetworkSessionStats("test", 0),
            new RpcOffsetProvider(), token => Task.Delay(1, CancellationToken.None), new FailOnErrorLogger(), false);
        var service = new RelayClientService(client, new FailOnErrorLogger());
        service.Start();
        Assert.True(client.Scheduler.RunFuncAsync(static _ => true).AsTask().Wait(TimeSpan.FromSeconds(5)), "The loop did not start");

        client.Stop();
        Thread.Sleep(50);
        client.Scheduler.RunSynchronously(static _ => { });
        service.Stop(); // Throws what the loop threw

        var late = Task.Run(() => client.Scheduler.RunSynchronously(static _ => { }));
        Assert.True(((IAsyncResult)late).AsyncWaitHandle.WaitOne(TimeSpan.FromSeconds(5)), "The call waits for a loop that has ended");
        Assert.IsType<InvalidOperationException>(late.Exception?.InnerException);
    }
}
