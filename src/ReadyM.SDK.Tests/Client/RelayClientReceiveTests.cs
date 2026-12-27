using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using Friflo.Engine.ECS;
using LiteNetLib;
using LiteNetLib.Utils;
using ReadyM.Api.Helpers;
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

/// <summary>
/// What a client does with the messages it receives, over a real connection: the registered handlers read each one on the
/// ECS thread, straight from the buffer it arrived in, and the buffer then goes back to LiteNetLib exactly once. The
/// test's own thread is the ECS thread, and a tick is one update of its scheduler.
/// </summary>
public class RelayClientReceiveTests : IDisposable
{
    private const int Timeout = 5000;
    private const int Batch = 50;

    // More messages at once than any test has, so none of a test's own needs a buffer that is not in the pool yet
    private const int PoolFill = 4 * Batch;

    private const RelayMessageCode BuiltIn = RelayMessageCode.EcsDelta;

    private static readonly PlayerId Me = new(1);
    private static readonly PlayerId Other = new(2);

    private readonly ErrorRecordingLogger _ecsErrors = new();
    private readonly ErrorRecordingLogger _clientErrors = new();
    private readonly PendingActionUpdater<CommandBufferSynced> _ecs;
    private readonly NetManager _server;
    private readonly RelayClient _client;
    private readonly RelayMessageCode _serverRpc;
    private readonly RelayMessageCode _relayedRpc;
    private volatile NetPeer? _peer;

    // LiteNetLib and the client do not show these: the client's connection, where it keeps what it is done with, and how
    // many messages of each code arrived
    private readonly NetManager _connection;
    private readonly ConcurrentDictionary<RelayMessageCode, (long Count, long Bytes)> _arrived;

    public RelayClientReceiveTests()
    {
        _ecs = new PendingActionUpdater<CommandBufferSynced>(null!, _ecsErrors);
        _ecs.SetThread(Thread.CurrentThread);

        var listener = new EventBasedNetListener();
        listener.ConnectionRequestEvent += request => request.Accept();
        listener.PeerConnectedEvent += peer =>
        {
            _peer = peer;
            var handshake = Message(RelayMessageCode.HandshakeConnected);
            handshake.Put(new ConnectionTicket());
            handshake.Put(Me);
            handshake.Put(1u);
            handshake.Put(0);
            Send(handshake);
        };
        _server = new NetManager(listener) { UnsyncedEvents = true, AutoRecycle = true };
        Assert.True(_server.Start());

        var offsets = new RpcOffsetProvider();
        _serverRpc = (RelayMessageCode)((int)RelayMessageCode.MinAnyCustomEvent + offsets.GetNextOffset(1, MessageRouting.ToServer));
        _relayedRpc = (RelayMessageCode)((int)RelayMessageCode.MinAnyCustomEvent + offsets.GetNextOffset(1, MessageRouting.BetweenClients));

        _client = new RelayClient("localhost", _server.LocalPort, new RelayConnectionOptions(), new NetworkSessionStats("test", 0),
            offsets, _ecs, token => Task.Delay(1, token), _clientErrors, false);
        _connection = Field<NetManager>(_client, "_client");
        _arrived = Field<ConcurrentDictionary<RelayMessageCode, (long, long)>>(_client, "_statsRecv");

        _client.Start();
        _client.RequestConnect();
        Assert.Equal(Me, _client.PlayerId);
    }

    public void Dispose()
    {
        _client.Dispose();
        _server.Stop();
    }

    // -- where it is read --------------------------------------------------------------------------------

    [Fact]
    public void Every_kind_of_message_reaches_its_handlers_on_the_ecs_thread_and_uncopied()
    {
        var heard = new List<(string Kind, int Value, Thread Thread, bool Uncopied)>();
        void Hear(string kind, NetDataReader reader) => heard.Add((kind, reader.GetInt(), Thread.CurrentThread, reader is NetPacketReader));
        _client.AddBuiltInMessageHandler(BuiltIn, (_, reader) => Hear("built-in", reader));
        _client.AddServerRpcMessageHandler(_serverRpc, (_, reader) => Hear("server", reader));
        _client.AddClientRpcMessageHandler(_relayedRpc, (header, reader) => Hear($"from {header.Sender.RawValue}", reader));

        SendNumbered(BuiltIn, 1);
        SendNumbered(_serverRpc, 2);
        SendRelayed(3);
        WaitForArrival(_relayedRpc, 1);
        Assert.Empty(heard);

        TickUntil(() => heard.Count == 3);

        var ecs = Thread.CurrentThread;
        Assert.Equal([("built-in", 1, ecs, true), ("server", 2, ecs, true), ("from 2", 3, ecs, true)], heard);
        AssertNoErrors();
    }

    /// <summary>A buffer given back before its message was read is used again by one of the messages behind it.</summary>
    [Fact]
    public void Messages_that_arrive_before_one_tick_keep_their_content_and_order()
    {
        const int count = 500;
        var heard = new List<(int Value, string Text)>();
        _client.AddServerRpcMessageHandler(_serverRpc, (_, reader) => heard.Add((reader.GetInt(), reader.GetString())));
        _client.AddBuiltInMessageHandler(BuiltIn, (_, reader) => heard.Add((reader.GetInt(), reader.GetString())));

        for (var i = 0; i < count; i++)
        {
            var message = Message(i % 3 == 0 ? BuiltIn : _serverRpc);
            message.Put(i);
            message.Put(Text(i));
            Send(message);
        }

        WaitForArrival(() => Arrived(BuiltIn) + Arrived(_serverRpc) == count);
        TickUntil(() => heard.Count >= count);

        Assert.Equal(Enumerable.Range(0, count).Select(i => (i, Text(i))), heard);
        AssertNoErrors();
    }

    /// <summary>
    /// What a session left queued runs before its end, which is queued behind it, and leaves the next session's messages
    /// as they were sent.
    /// </summary>
    [Fact]
    public void Messages_queued_at_a_disconnect_run_before_it_and_the_next_sessions_after()
    {
        var heard = new List<string>();
        _client.AddServerRpcMessageHandler(_serverRpc, (_, reader) => heard.Add($"{reader.GetInt()}"));
        _client.OnDisconnected += _ => _ecs.Schedule(static (_, heard0) => heard0.Add("disconnected"), heard);

        for (var i = 0; i < Batch; i++)
            SendNumbered(_serverRpc, i);
        WaitForArrival(_serverRpc, Batch);

        // The disconnect is queued by another thread, as when the connection drops
        var peer = _peer;
        Task.Run(_client.RequestDisconnect).Wait(Timeout);
        Task.Run(_client.RequestConnect).Wait(Timeout);
        Assert.NotSame(peer, _peer);

        for (var i = 0; i < Batch; i++)
            SendNumbered(_serverRpc, 1000 + i);
        WaitForArrival(_serverRpc, 2 * Batch);
        TickUntil(() => heard.Count >= 2 * Batch + 1);

        Assert.Equal(
            [.. Enumerable.Range(0, Batch).Select(i => $"{i}"), "disconnected", .. Enumerable.Range(1000, Batch).Select(i => $"{i}")],
            heard);
        AssertNoErrors();
    }

    // -- what is given back ------------------------------------------------------------------------------

    [Fact]
    public void A_handled_message_is_given_back_once()
    {
        var handled = 0;
        _client.AddServerRpcMessageHandler(_serverRpc, (_, _) => handled++);
        _client.AddClientRpcMessageHandler(_relayedRpc, (_, _) => handled++);

        AssertGivenBackOnce(() =>
        {
            for (var i = 0; i < Batch; i++)
            {
                SendNumbered(_serverRpc, i);
                SendRelayed(i);
            }

            TickUntil(() => handled == 2 * Batch);
        });
        AssertNoErrors();
    }

    [Fact]
    public void A_message_whose_handler_throws_is_given_back_once()
    {
        _client.AddServerRpcMessageHandler(_serverRpc, (_, _) => throw new InvalidOperationException("Handler failed"));

        AssertGivenBackOnce(() =>
        {
            for (var i = 0; i < Batch; i++)
                SendNumbered(_serverRpc, i);

            TickUntil(() => _ecsErrors.Errors.Count == Batch);
        });
        Assert.Empty(_clientErrors.Errors);
    }

    [Fact]
    public void A_message_nobody_handles_is_given_back_once()
    {
        AssertGivenBackOnce(() =>
        {
            for (var i = 0; i < Batch; i++)
            {
                SendNumbered(_serverRpc, i);
                SendRelayed(i);
                SendNumbered(RelayMessageCode.EcsSnapshot, i);
            }

            TickUntil(() => _clientErrors.Errors.Count == 3 * Batch);
        });
        Assert.Empty(_ecsErrors.Errors);
    }

    /// <summary>Handled on the network thread, on the way that ends early as well: a join of a player who is there already.</summary>
    [Fact]
    public void A_connection_message_is_given_back_once()
    {
        var connected = 0;
        _client.OnOtherPlayerConnected += (_, _) => Interlocked.Increment(ref connected);

        AssertGivenBackOnce(() =>
        {
            for (var i = 0; i < Batch; i++)
                Send(OtherPlayerConnected(Other));

            WaitForArrival(RelayMessageCode.OtherPlayerConnectionEvent, Batch);
        });
        Assert.Equal(1, connected);
        Assert.False(_ecs.Update(), "A connection message was queued for the ECS thread");
    }

    [Fact]
    public void A_connection_message_that_cannot_be_read_is_given_back_once()
        => AssertGivenBackOnce(() =>
        {
            // Unreliable, since a reliable channel stops at a message whose handling threw
            for (var i = 1; i <= 10; i++)
            {
                _peer!.Send(Message(RelayMessageCode.AreaEvent), DeliveryMethod.Unreliable);
                WaitForArrival(RelayMessageCode.AreaEvent, i);
            }

            // After an exception LiteNetLib's receive loop keeps one empty packet until the next message goes through
            Send(OtherPlayerConnected(Other));
            WaitForArrival(RelayMessageCode.OtherPlayerConnectionEvent, 1);
        });

    [Fact]
    public void A_message_that_arrives_after_we_disconnected_is_given_back_once()
    {
        var delivered = 0;
        var handled = 0;
        using var sent = new ManualResetEventSlim();
        _client.AddServerRpcMessageHandler(_serverRpc, (_, _) => handled++);

        // Runs after the client's own handler, for every message LiteNetLib delivers to it
        Field<EventBasedNetListener>(_client, "_listener").NetworkReceiveEvent += (_, _, _, _) => Interlocked.Increment(ref delivered);

        // Disconnects while the first message is handled, once the ones behind it are on their way
        _client.OnOtherPlayerConnected += (_, _) =>
        {
            sent.Wait(Timeout);
            _client.RequestDisconnect();
        };

        AssertGivenBackOnce(() =>
        {
            Interlocked.Exchange(ref delivered, 0);
            Send(OtherPlayerConnected(Other));
            for (var i = 0; i < Batch; i++)
                SendNumbered(_serverRpc, i);
            Thread.Sleep(200);
            sent.Set();

            Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref delivered) > 1, Timeout), "Nothing was delivered after the disconnect");
            Thread.Sleep(200);
        });
        Assert.False(_ecs.Update(), "A message of the closed session was queued");
        Assert.Equal(0, handled);
    }

    [Fact]
    public void The_reason_a_server_disconnects_us_with_is_read_and_given_back_once()
    {
        var reason = DisconnectedReason.Unknown;
        using var disconnected = new ManualResetEventSlim();
        _client.OnDisconnected += context =>
        {
            reason = context.LastDisconnectedReason;
            disconnected.Set();
        };

        AssertGivenBackOnce(() =>
        {
            _peer!.Disconnect([(byte)DisconnectedReason.Timeout]);
            Assert.True(disconnected.Wait(Timeout), "The client was not disconnected");
        });
        Assert.Equal(DisconnectedReason.Timeout, reason);
    }

    // -- helpers -----------------------------------------------------------------------------------------

    /// <summary>
    /// Runs <paramref name="receive"/> and checks that LiteNetLib's pools hold what they held before: a message kept is
    /// missing from them, and one given back twice is in the readers' pool twice.
    /// </summary>
    private void AssertGivenBackOnce(Action receive)
    {
        FillPools();
        var packets = _connection.PoolCount;
        var readers = IdleReaders().Count;
        Assert.True(Math.Min(packets, readers) >= PoolFill, "Handled messages were not given back");

        receive();

        SpinWait.SpinUntil(() => _connection.PoolCount == packets && IdleReaders().Count == readers, 2000);
        Assert.Equal(packets, _connection.PoolCount);
        var idle = IdleReaders();
        Assert.Equal(idle.Count, idle.Distinct().Count());
        Assert.Equal(readers, idle.Count);
    }

    private void FillPools()
    {
        var filler = _serverRpc + 100;
        var seen = 0;
        void Count(ServerEventHeader header, NetDataReader reader) => seen++;
        _client.AddServerRpcMessageHandler(filler, Count);

        for (var i = 0; i < PoolFill; i++)
            SendNumbered(filler, i);
        WaitForArrival(filler, PoolFill);
        TickUntil(() => seen == PoolFill);

        _client.RemoveServerRpcMessageHandler(filler, Count);
        Thread.Sleep(100);
    }

    /// <summary>LiteNetLib's pool of events, each of which owns one reader. Ends at the first one that is in it twice.</summary>
    private List<object> IdleReaders()
    {
        var lockObject = Field<object>(_connection, "_eventLock");
        var idle = new List<object>();
        var seen = new HashSet<object>();

        lock (lockObject)
        {
            var next = FieldOrNull(_connection, "_netEventPoolHead");
            while (next is not null)
            {
                idle.Add(next);
                if (!seen.Add(next))
                    break;
                next = FieldOrNull(next, "Next");
            }
        }

        return idle;
    }

    private static NetDataWriter Message(RelayMessageCode code)
    {
        var message = new NetDataWriter();
        message.PutMessageCode(code);
        return message;
    }

    private static NetDataWriter OtherPlayerConnected(PlayerId player)
    {
        var message = Message(RelayMessageCode.OtherPlayerConnectionEvent);
        message.Put(player);
        message.Put(true);
        return message;
    }

    private static string Text(int i) => $"message {i} {new string((char)('a' + i % 26), i % 40)}";

    private void SendNumbered(RelayMessageCode code, int value)
    {
        var message = Message(code);
        message.Put(value);
        Send(message);
    }

    private void SendRelayed(int value)
    {
        var message = new NetDataWriter();
        message.PutCustomRelayEventHeader(_relayedRpc, Other, RelayMode.AreaOfInterestOthers);
        message.Put(value);
        Send(message);
    }

    private void Send(NetDataWriter message) => _peer!.Send(message, DeliveryMethod.ReliableOrdered);

    private long Arrived(RelayMessageCode code) => _arrived.TryGetValue(code, out var stats) ? stats.Count : 0;

    private void WaitForArrival(RelayMessageCode code, long count) => WaitForArrival(() => Arrived(code) >= count);

    private static void WaitForArrival(Func<bool> arrived)
        => Assert.True(SpinWait.SpinUntil(arrived, Timeout), "The messages did not arrive");

    // Not SpinUntil, which may be left while a condition that ticks is still to be checked once more
    private void TickUntil(Func<bool> done)
    {
        var waited = Stopwatch.StartNew();
        while (!done() && waited.ElapsedMilliseconds < Timeout)
        {
            _ecs.Update();
            Thread.Sleep(1);
        }

        Assert.True(done(), "The messages were not handled");
    }

    private void AssertNoErrors()
    {
        Assert.Empty(_ecsErrors.Errors);
        Assert.Empty(_clientErrors.Errors);
    }

    private static T Field<T>(object owner, string name) => (T)FieldOrNull(owner, name)!;

    private static object? FieldOrNull(object owner, string name)
        => owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.GetValue(owner);
}
