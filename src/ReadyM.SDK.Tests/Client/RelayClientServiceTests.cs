using Microsoft.Extensions.Logging.Abstractions;
using ReadyM.Api.Multiplayer.Client;
using ReadyM.Api.Multiplayer.RPC;
using ReadyM.SDK.Client.Relay;
using ReadyM.SDK.Client.Relay.Host;
using ReadyM.SDK.Client.Relay.Utilities;

namespace ReadyM.SDK.Tests.Client;

public class RelayClientServiceTests
{
    [Fact]
    public void StopReturnsWhileTheClientLoopIsWaiting()
    {
        // The wait ignores the stop token, so the loop sees the stop only when the wait ends, after Stop has begun.
        var client = new RelayClient("localhost", 1, new RelayConnectionOptions(), new NetworkSessionStats("test", 0),
            new RpcOffsetProvider(), _ => Task.Delay(200), NullLogger.Instance, false);
        var service = new RelayClientService(client, NullLogger.Instance);
        service.Start();
        Thread.Sleep(50);

        var stop = Task.Run(service.Stop);

        Assert.True(stop.Wait(TimeSpan.FromSeconds(5)), "Stop did not return");
    }
}
