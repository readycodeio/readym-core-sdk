using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using Friflo.Engine.ECS;
using LiteNetLib;
using LiteNetLib.Utils;
using ReadyM.Api.Helpers;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.Client;
using ReadyM.Api.Multiplayer.ECS;
using ReadyM.Api.Multiplayer.Extensions;
using ReadyM.Api.Multiplayer.Protocol;
using ReadyM.Api.Multiplayer.Protocol.Enums;
using ReadyM.Api.Multiplayer.RPC;
using ReadyM.Api.Multiplayer.Serialization;
using ReadyM.SDK.Attributes;
using ReadyM.SDK.Client.Relay;
using ReadyM.SDK.Client.Relay.Utilities;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Events;
using ReadyM.SDK.TestHarness;
using RelayMode = ReadyM.Api.Multiplayer.Protocol.Enums.RelayMode;

namespace ReadyM.SDK.Tests.Client;

/// <summary>
/// What a client does with the messages it receives, over a real connection: every callback comes on the network thread,
/// a handler owns the message it is given, and each message goes back to LiteNetLib exactly once. The test's own thread is
/// the ECS thread, and a tick is one update of its scheduler.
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
            offsets, token => Task.Delay(1, token), _clientErrors, false);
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

    // -- where it is raised ------------------------------------------------------------------------------

    /// <summary>Every code there is, so that none can be the one that comes on another thread.</summary>
    [Fact]
    public void Every_callback_is_raised_on_the_network_thread()
    {
        var network = new HashSet<Thread>();
        var heard = new ConcurrentQueue<(string Kind, Thread Thread, bool Uncopied)>();
        void Hear(string kind, NetDataReader reader)
        {
            heard.Enqueue((kind, Thread.CurrentThread, reader is NetPacketReader));
            reader.Release();
        }

        // LiteNetLib's own callback, after the client's
        Field<EventBasedNetListener>(_client, "_listener").NetworkReceiveEvent += (_, _, _, _) => network.Add(Thread.CurrentThread);

        RelayMessageCode[] ownCodes =
        [
            RelayMessageCode.HandshakeConnected, RelayMessageCode.AreaEvent, RelayMessageCode.OtherPlayerConnectionEvent,
            RelayMessageCode.OtherPlayerAreaEvent, RelayMessageCode.RequestSetActiveCellsEvent
        ];
        var builtIns = Enumerable.Range((int)RelayMessageCode.MinBuiltInEvent, RelayMessageCode.MaxBuiltInEvent - RelayMessageCode.MinBuiltInEvent + 1)
            .Select(code => (RelayMessageCode)code).Except(ownCodes).ToArray();
        foreach (var code in builtIns)
            _client.AddBuiltInMessageHandler(code, (header, reader) => Hear($"{(int)header.EventCode}", reader), takesOwnership: true);
        _client.AddServerRpcMessageHandler(_serverRpc, (_, reader) => Hear("server", reader), takesOwnership: true);
        _client.AddClientRpcMessageHandler(_relayedRpc, (header, reader) => Hear($"from {header.Sender.RawValue}", reader), takesOwnership: true);
        _client.OnOtherPlayerConnected += (_, _) => heard.Enqueue(("connected", Thread.CurrentThread, true));

        foreach (var code in builtIns)
            SendNumbered(code, 1);
        SendNumbered(_serverRpc, 2);
        SendRelayed(3);
        Send(OtherPlayerConnected(Other));

        // Nothing ticks here
        Assert.True(SpinWait.SpinUntil(() => heard.Count == builtIns.Length + 3, Timeout), "The messages did not arrive");
        Assert.True(SpinWait.SpinUntil(() => Arrived(RelayMessageCode.OtherPlayerConnectionEvent) == 1, Timeout));

        Assert.Equal([.. builtIns.Select(code => $"{(int)code}"), "server", "from 2", "connected"], heard.Select(h => h.Kind));
        var thread = Assert.Single(network);
        Assert.NotSame(Thread.CurrentThread, thread);
        Assert.All(heard, h => Assert.Same(thread, h.Thread));
        Assert.All(heard, h => Assert.True(h.Uncopied, h.Kind));
        AssertNoErrors();
    }

    // -- what a handler owns -----------------------------------------------------------------------------

    /// <summary>A buffer given back before its message was read is used again by one of the messages behind it.</summary>
    [Fact]
    public void Messages_that_arrive_before_one_tick_keep_their_content_and_order()
    {
        const int count = 500;
        var heard = new List<(int Value, string Text)>();
        _client.AddServerRpcMessageHandler(_serverRpc, OnEcsThread(reader => heard.Add((reader.GetInt(), reader.GetString()))), takesOwnership: true);
        _client.AddBuiltInMessageHandler(BuiltIn, OnEcsThread(reader => heard.Add((reader.GetInt(), reader.GetString()))), takesOwnership: true);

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
        _client.AddServerRpcMessageHandler(_serverRpc, OnEcsThread(reader => heard.Add($"{reader.GetInt()}")), takesOwnership: true);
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

    /// <summary>Two mods on one RPC and a listener next to them, each of which reads on, keeps and releases its own reader.</summary>
    [Fact]
    public void Several_handlers_each_read_the_whole_message_and_it_is_given_back_once()
    {
        var heard = new List<(string Who, int Value, string Text)>();
        Action<ServerEventHeader, NetDataReader> Hear(string who)
            => OnEcsThread(reader => heard.Add((who, reader.GetInt(), reader.GetString())));
        _client.AddServerRpcMessageHandler(_serverRpc, Hear("first"), takesOwnership: true);
        _client.AddServerRpcMessageHandler(_serverRpc, Hear("second"), takesOwnership: true);

        AssertGivenBackOnce(() =>
        {
            _client.AddAnyServerRpcMessageHandler(Hear("listener"), takesOwnership: true);

            for (var i = 0; i < Batch; i++)
            {
                var message = Message(_serverRpc);
                message.Put(i);
                message.Put(Text(i));
                Send(message);
            }

            TickUntil(() => heard.Count == 3 * Batch);
        });

        Assert.Equal(
            Enumerable.Range(0, Batch).SelectMany(i => new[] { "first", "second", "listener" }.Select(who => (who, i, Text(i)))), heard);
        AssertNoErrors();
    }

    /// <summary>Added after the owner, one of them for the code and one for any, and one of them throws after it read.</summary>
    [Fact]
    public void Handlers_that_do_not_take_ownership_read_the_message_itself_before_the_owner()
    {
        var heard = new ConcurrentQueue<(string Who, int Value, bool Uncopied)>();
        void Hear(string who, NetDataReader reader) => heard.Enqueue((who, reader.GetInt(), reader is NetPacketReader));

        AssertGivenBackOnce(() =>
        {
            _client.AddServerRpcMessageHandler(_serverRpc, (_, reader) =>
            {
                Hear("owner", reader);
                reader.Release();
            }, takesOwnership: true);
            _client.AddServerRpcMessageHandler(_serverRpc, (_, reader) =>
            {
                Hear("observer", reader);
                throw new InvalidOperationException("Observer failed");
            }, takesOwnership: false);
            _client.AddAnyServerRpcMessageHandler((_, reader) => Hear("any", reader), takesOwnership: false);

            SendNumbered(_serverRpc, 7);
            WaitForArrival(() => heard.Count == 3);
        });

        Assert.Equal([("observer", 7, true), ("any", 7, true), ("owner", 7, true)], heard);
        Assert.Single(_clientErrors.Errors);
    }

    [Fact]
    public void A_message_only_read_by_handlers_that_do_not_take_ownership_is_given_back_once()
    {
        var heard = 0;
        Action<ServerEventHeader, NetDataReader> observer = (_, reader) => Interlocked.Add(ref heard, reader.GetInt());

        AssertGivenBackOnce(() =>
        {
            _client.AddServerRpcMessageHandler(_serverRpc, observer, takesOwnership: false);
            _client.AddServerRpcMessageHandler(_serverRpc, observer, takesOwnership: false);

            for (var i = 0; i < Batch; i++)
                SendNumbered(_serverRpc, 1);

            WaitForArrival(() => Volatile.Read(ref heard) == 2 * Batch);
        });
        AssertNoErrors();

        _client.RemoveServerRpcMessageHandler(_serverRpc, observer);
        _client.RemoveServerRpcMessageHandler(_serverRpc, observer);
        SendNumbered(_serverRpc, 1);

        WaitForArrival(() => _clientErrors.Errors.Count == 1);
        Assert.Equal(2 * Batch, heard);
    }

    [Fact]
    public void Giving_a_message_to_its_handlers_allocates_nothing()
    {
        var ofCode = default(MessageHandlers<Action<ServerEventHeader, NetDataReader>>)
            .Add((_, _) => { }, takesOwnership: false).Add((_, _) => { }, takesOwnership: true);
        var ofAny = default(MessageHandlers<Action<ServerEventHeader, NetDataReader>>).Add((_, _) => { }, takesOwnership: false);
        var reader = new NetDataReader([1, 2, 3]);
        void Invoke()
            => MessageHandlers<Action<ServerEventHeader, NetDataReader>>.Invoke(ofCode, ofAny, reader, _serverRpc,
                new ServerEventHeader(_serverRpc, Other), static (handler, header, reader0) => handler(header, reader0), _clientErrors);
        Invoke();

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++)
            Invoke();

        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
    }

    /// <summary>The one that throws has a copy, so nothing is lost: the message itself is the next handler's.</summary>
    [Fact]
    public void A_handler_that_throws_on_the_network_thread_is_logged_and_the_next_one_runs()
    {
        var heard = 0;
        _client.AddServerRpcMessageHandler(_serverRpc, (_, reader) => throw new InvalidOperationException($"Failed at {reader.GetInt()}"), takesOwnership: true);
        _client.AddServerRpcMessageHandler(_serverRpc, OnEcsThread(reader => heard += reader.GetInt()), takesOwnership: true);

        AssertGivenBackOnce(() =>
        {
            for (var i = 0; i < Batch; i++)
                SendNumbered(_serverRpc, 1);

            TickUntil(() => heard == Batch);
        });
        Assert.Equal(Batch, _clientErrors.Errors.Count);
        Assert.Empty(_ecsErrors.Errors);
    }

    // -- networked events --------------------------------------------------------------------------------

    /// <summary>One event is read, one is cut short and one handler fails: the message goes back each time.</summary>
    [Fact]
    public void An_event_runs_on_the_ecs_thread_and_its_message_is_given_back_once()
    {
        var handlers = new HitEventHandlers();
        var queue = new GameEventQueue(_ecsErrors, RpcSide.Client);
        var registry = new GameEventRegistry(queue, [new NetworkedGameEventRegistration<HitEvent>(
            new HitEventContract(_serverRpc), new StubInternedStrings(), new FakeNetworkedEntities(), _clientErrors)]);
        var logger = new FailOnErrorLogger();
        using var transport = new ClientGameEventTransport(registry, _client, null!,
            new PredictedRaiseRegistry(new GuessedValueRegistry(new PredictionDeltaHooks(), logger), logger), _ecs);
        var events = new GameEventCoordinator(queue, [new GameEventHandlerSet<HitEvent>([handlers])], [transport]);
        transport.OnScopeStart();

        AssertGivenBackOnce(() =>
        {
            for (var i = 0; i < Batch; i++)
            {
                SendHit(i);
                Send(Message(_serverRpc));
                SendHit(-1);
            }

            TickUntil(() => _ecsErrors.Errors.Count == Batch, events);
        });

        Assert.Equal(Enumerable.Range(0, Batch), handlers.Applied);
        Assert.Same(Thread.CurrentThread, Assert.Single(handlers.RanOn));
        Assert.Empty(_clientErrors.Errors);
    }

    private void SendHit(int damage)
    {
        var message = Message(_serverRpc);
        new NetworkedEventHeader(false, Other).Write(message);
        message.Put(damage);
        Send(message);
    }

    private struct HitEvent : INetworkedEvent
    {
        public int Damage;

        public readonly RelayMessageCode Code => default;

        public readonly void WriteNetwork(NetDataWriter writer, in NetworkSerializationContext context) => writer.Put(Damage);
    }

    private sealed class HitEventHandlers : IGameEventHandlers<HitEvent>
    {
        public List<int> Applied { get; } = [];

        public HashSet<Thread> RanOn { get; } = [];

        public string Mod => "Hit";

        public IReadOnlyList<string> After => [];

        public void Run(Stage stage, ref HitEvent e, EventContext ctx)
        {
            RanOn.Add(Thread.CurrentThread);
            if (e.Damage < 0)
                throw new InvalidOperationException("Handler failed");
            if (stage == Stage.Apply)
                Applied.Add(e.Damage);
        }
    }

    // The event names no entity, so nothing asks for a reader of them
    private sealed class HitEventContract(RelayMessageCode code) : INetworkedEventContract<HitEvent>
    {
        public RelayMessageCode Code => code;

        public EventScope Scope => EventScope.Global;

        public Replication Replication => Replication.Anyone;

        public EntityHandle? Subject(in HitEvent e) => null;

        public bool TryArea(in HitEvent e, out FullAreaId area)
        {
            area = default;
            return false;
        }

        public bool TryCell(in HitEvent e, out FullCellId cell)
        {
            cell = default;
            return false;
        }

        public PlayerId Target(in HitEvent e) => PlayerId.Invalid;

        public bool TryRead(INetworkedEventEntityReader entities, NetDataReader reader, in NetworkSerializationContext context, out HitEvent e)
        {
            e = new HitEvent { Damage = reader.GetInt() };
            return true;
        }

        public void WriteReason(NetDataWriter writer, in NetworkSerializationContext context, object? reason) { }

        public object? ReadReason(NetDataReader reader, in NetworkSerializationContext context) => null;
    }

    // -- what is given back ------------------------------------------------------------------------------

    [Fact]
    public void A_handled_message_is_given_back_once()
    {
        var handled = 0;
        var released = 0;
        _client.AddServerRpcMessageHandler(_serverRpc, OnEcsThread(_ => handled++), takesOwnership: true);
        _client.AddClientRpcMessageHandler(_relayedRpc, (_, reader) =>
        {
            reader.Release();
            Interlocked.Increment(ref released);
        }, takesOwnership: true);

        AssertGivenBackOnce(() =>
        {
            for (var i = 0; i < Batch; i++)
            {
                SendNumbered(_serverRpc, i);
                SendRelayed(i);
            }

            TickUntil(() => handled == Batch && Volatile.Read(ref released) == Batch);
        });
        AssertNoErrors();
    }

    [Fact]
    public void A_message_whose_handler_throws_on_the_ecs_thread_is_given_back_once()
    {
        _client.AddServerRpcMessageHandler(_serverRpc, OnEcsThread(_ => throw new InvalidOperationException("Handler failed")), takesOwnership: true);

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
        _client.AddServerRpcMessageHandler(_serverRpc, OnEcsThread(_ => handled++), takesOwnership: true);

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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_handler_that_never_releases_its_messages_is_reported_once(bool throws)
    {
        _client.AddServerRpcMessageHandler(_serverRpc, (_, _) =>
        {
            if (throws)
                throw new InvalidOperationException("Failed before the release");
        }, takesOwnership: true);

        const int count = ReceiveBufferLeakCheck.SuspectedLeak + PoolFill;
        for (var i = 0; i < count; i++)
            SendNumbered(_serverRpc, i);
        // Handled after all of them, so nothing is logged any more
        FillPools();

        Assert.Single(_clientErrors.Errors, error => error.StartsWith("Suspected leak"));
    }

    [Fact]
    public void Many_more_messages_than_the_limit_are_not_reported_when_each_is_released()
    {
        for (var sent = 0; sent < 2 * ReceiveBufferLeakCheck.SuspectedLeak; sent += PoolFill)
            FillPools();

        AssertNoErrors();
    }

    // -- helpers -----------------------------------------------------------------------------------------

    /// <summary>A handler as the game has them: moves the message to the ECS thread, and releases it when it is read.</summary>
    private Action<ServerEventHeader, NetDataReader> OnEcsThread(Action<NetDataReader> read)
        => (_, reader) => _ecs.Schedule(static (_, read0, reader0) =>
        {
            try
            {
                read0(reader0);
            }
            finally
            {
                reader0.Release();
            }
        }, read, reader);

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
        var count = OnEcsThread(_ => seen++);
        _client.AddServerRpcMessageHandler(filler, count, takesOwnership: true);

        for (var i = 0; i < PoolFill; i++)
            SendNumbered(filler, i);
        WaitForArrival(filler, PoolFill);
        TickUntil(() => seen == PoolFill);

        _client.RemoveServerRpcMessageHandler(filler, count);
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
    private void TickUntil(Func<bool> done, GameEventCoordinator? events = null)
    {
        var waited = Stopwatch.StartNew();
        while (!done() && waited.ElapsedMilliseconds < Timeout)
        {
            _ecs.Update();
            events?.Drain();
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
