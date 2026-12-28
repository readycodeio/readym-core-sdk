using LiteNetLib.Utils;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.Protocol;
using ReadyM.Api.Multiplayer.Protocol.Enums;
using ReadyM.SDK.TestHarness;

namespace ReadyM.SDK.Tests.Rpc;

public class RpcApiErrorTests
{
    private const RelayMessageCode Code = RelayMessageCode.MinAnyCustomEvent;

    /// <summary>The relay calls the handler across the interop boundary, which an exception must never reach.</summary>
    [Fact]
    public void What_a_handler_throws_is_logged_and_does_not_reach_the_relay()
    {
        var relay = new FakeRpcRelay();
        var logger = new ErrorRecordingLogger();
        using var rpc = relay.CreateRpcApi(logger);
        var read = 0;
        rpc.AddServerRpcMessageHandler(Code, (ServerEventHeader _, NetDataReader reader) => read = reader.GetInt());

        relay.Deliver(Code, new PlayerId(1), new NetDataWriter(), DimensionId.Main);
        var whole = new NetDataWriter();
        whole.Put(7);
        relay.Deliver(Code, new PlayerId(1), whole, DimensionId.Main);

        Assert.Single(logger.Errors);
        Assert.Equal(7, read);
    }
}
