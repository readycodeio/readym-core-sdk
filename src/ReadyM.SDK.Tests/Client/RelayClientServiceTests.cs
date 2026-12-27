using ReadyM.Api.Multiplayer.Client;
using ReadyM.Api.Multiplayer.ECS.Systems;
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
            new RpcOffsetProvider(), new ReceiveSystem(new FailOnErrorLogger()).Scheduler, _ => Task.Delay(200), new FailOnErrorLogger(), false);
        var service = new RelayClientService(client, new FailOnErrorLogger());
        service.Start();
        Thread.Sleep(50);

        var stop = Task.Run(service.Stop);

        Assert.True(stop.Wait(TimeSpan.FromSeconds(5)), "Stop did not return");
    }
}
