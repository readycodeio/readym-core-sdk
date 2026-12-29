using LiteNetLib;
using LiteNetLib.Utils;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.Protocol;
using ReadyM.Api.Multiplayer.Protocol.Enums;
using ReadyM.Relay.Server.Sdk.Rpc;
using ReadyM.SDK.TestHarness;

namespace ReadyM.SDK.Tests.Rpc;

// After Dispose every member that reaches the relay or the pins throws, so a mod touching RPC after shutdown fails loudly.
// Only removing a handler does nothing: whoever added one may be disposed after RpcApi
public class RpcApiDisposeTests
{
    private const RelayMessageCode Code = (RelayMessageCode)ushort.MaxValue;

    private static void Handler(ServerEventHeader header, NetDataReader reader)
    {
    }

    [Fact]
    public void Every_member_but_the_remove_throws_after_dispose()
    {
        var relay = new FakeRpcRelay();
        var rpc = relay.CreateRpcApi();
        rpc.AddServerRpcMessageHandler(Code, Handler);

        rpc.Dispose();

        Assert.Throws<ObjectDisposedException>(() => rpc.AddServerRpcMessageHandler(Code, Handler));
        rpc.RemoveServerRpcMessageHandler(Code, Handler);
        Assert.Throws<ObjectDisposedException>(() => rpc.SendToOne(new PlayerId(1), new NetDataWriter(), DeliveryMethod.ReliableOrdered));
        Assert.Throws<ObjectDisposedException>(() => rpc.NameMessageCode(Code, "Some.Mod.Message"));
    }

    [Fact]
    public void Disposing_twice_is_one_dispose()
    {
        var rpc = new FakeRpcRelay().CreateRpcApi();

        rpc.Dispose();
        rpc.Dispose();

        Assert.Throws<ObjectDisposedException>(() => rpc.AddServerRpcMessageHandler(Code, Handler));
    }
}
