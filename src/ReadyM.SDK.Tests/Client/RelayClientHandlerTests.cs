using LiteNetLib;
using LiteNetLib.Utils;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.Client;
using ReadyM.Api.Multiplayer.Extensions;
using ReadyM.Api.Multiplayer.Protocol;
using ReadyM.Api.Multiplayer.Protocol.Enums;
using ReadyM.Api.Multiplayer.RPC;
using ReadyM.SDK.Client.Relay;
using ReadyM.SDK.Client.Relay.Utilities;
using ReadyM.SDK.TestHarness;

namespace ReadyM.SDK.Tests.Client;

/// <summary>Which handlers a client calls for a message, over a real connection.</summary>
public sealed class RelayClientHandlerTests : IDisposable
{
    private const int Timeout = 5000;
    private const RelayMessageCode First = RelayMessageCode.MinAnyCustomEvent;
    private const RelayMessageCode Last = (RelayMessageCode)ushort.MaxValue;

    private readonly ErrorRecordingLogger _errors = new();
    private readonly NetManager _server;
    private readonly RelayClient _client;
    private readonly List<string> _heard = [];
    private volatile NetPeer? _peer;

    public RelayClientHandlerTests()
    {
        var listener = new EventBasedNetListener();
        listener.ConnectionRequestEvent += request => request.Accept();
        listener.PeerConnectedEvent += peer =>
        {
            var handshake = new NetDataWriter();
            handshake.PutMessageCode(RelayMessageCode.HandshakeConnected);
            handshake.Put(new ConnectionTicket());
            handshake.Put(new PlayerId(1));
            handshake.Put(1u);
            handshake.Put(0);
            peer.Send(handshake, DeliveryMethod.ReliableOrdered);
            _peer = peer;
        };
        _server = new NetManager(listener) { UnsyncedEvents = true, AutoRecycle = true };
        Assert.True(_server.Start());

        _client = new RelayClient("localhost", _server.LocalPort, new RelayConnectionOptions(), new NetworkSessionStats("test", 0),
            new RpcOffsetProvider(), token => Task.Delay(1, token), _errors, false);
        _client.Start();
        _client.RequestConnect();
        Assert.True(SpinWait.SpinUntil(() => _peer is not null && _client.PlayerId is not null, Timeout), "The client did not connect");
    }

    public void Dispose()
    {
        _client.Dispose();
        _server.Stop();
    }

    /// <summary>The last code is ushort.MaxValue, and counting up to it in a ushort would wrap round forever.</summary>
    [Fact]
    public void A_handler_for_the_last_code_is_added_and_invoked()
    {
        _client.AddServerRpcMessageHandler(Last - 1, Last, Hear("handler"), takesOwnership: false);

        Send(Last, 7);

        Assert.Equal(["handler 7"], _heard);
        Assert.Empty(_errors.Errors);
    }

    [Fact]
    public void A_removed_handler_is_not_invoked_and_the_code_is_unhandled_again()
    {
        var handler = Hear("removed");
        _client.AddServerRpcMessageHandler(First, handler, takesOwnership: false);
        _client.RemoveServerRpcMessageHandler(First, handler);

        Send(First, 7);

        Assert.Empty(_heard);
        Assert.Equal([$"Unhandled server RPC code: {First}"], _errors.Errors);
    }

    /// <summary>A built-in handler's range ends at the built-in codes, and a mod's starts above them.</summary>
    [Fact]
    public void A_handler_for_the_wrong_kind_of_code_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => _client.AddBuiltInMessageHandler(RelayMessageCode.EcsDelta, RelayMessageCode.MinAnyCustomEvent, Hear("built-in"), takesOwnership: false));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => _client.AddServerRpcMessageHandler(RelayMessageCode.EcsDelta, Hear("server RPC"), takesOwnership: false));
    }

    /// <summary>A listener for every server message hears mod codes, and a built-in listener does not.</summary>
    [Fact]
    public void An_any_listener_hears_its_own_kind_of_message_beside_the_handlers_of_its_code()
    {
        _client.AddServerRpcMessageHandler(First, Hear("handler"), takesOwnership: false);
        _client.AddAnyBuiltInMessageHandler(Hear("any built-in"), takesOwnership: false);
        _client.AddAnyServerRpcMessageHandler(Hear("any server RPC"), takesOwnership: false);

        Send(RelayMessageCode.EcsDelta, 1);
        Send(First, 2);

        Assert.Equal(["any built-in 1", "handler 2", "any server RPC 2"], _heard);
        Assert.Empty(_errors.Errors);
    }

    private Action<ServerEventHeader, NetDataReader> Hear(string who) => (_, reader) => _heard.Add($"{who} {reader.GetInt()}");

    // Returns once the client is done with the message: another player's connection, sent behind it, is handled after it
    private void Send(RelayMessageCode code, int value)
    {
        // Not disposed, since the network thread may still be inside Set when the wait returns
        var done = new ManualResetEventSlim();
        void Done(IRelayClientNetworkThreadContext context, PlayerId player) => done.Set();
        _client.OnOtherPlayerConnected += Done;

        var message = new NetDataWriter();
        message.PutMessageCode(code);
        message.Put(value);
        _peer!.Send(message, DeliveryMethod.ReliableOrdered);

        var other = new NetDataWriter();
        other.PutMessageCode(RelayMessageCode.OtherPlayerConnectionEvent);
        other.Put(new PlayerId((ushort)(value + 1)));
        other.Put(true);
        _peer.Send(other, DeliveryMethod.ReliableOrdered);

        Assert.True(done.Wait(Timeout), "The message did not arrive");
        _client.OnOtherPlayerConnected -= Done;
    }
}
