using System.Collections.Concurrent;
using System.Diagnostics;
using LiteNetLib;
using LiteNetLib.Utils;
using Microsoft.Extensions.Logging;
using ReadyM.Api.Helpers;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.Client;
using ReadyM.Api.Multiplayer.Extensions;
using ReadyM.Api.Multiplayer.Protocol;
using ReadyM.Api.Multiplayer.Protocol.Enums;
using ReadyM.Api.Multiplayer.RPC;
using ReadyM.SDK.Client.Relay.Utilities;

namespace ReadyM.SDK.Client.Relay;

internal class RelayClient : IRelayClient
{
    private class NetworkThreadContext : IRelayClientNetworkThreadContext
    {
        public readonly List<PlayerId> AllPlayers = [];
        public readonly List<PlayerId> AreaPlayers = [];
        public readonly List<CellId> ActiveCells = [];

        public bool IsConnected { get; set; }
        public PlayerId? PlayerId { get; set; }
        public FullAreaId? CurrentAreaId { get; set; }

        ReadOnlyList<CellId> IRelayClientNetworkThreadContext.ActiveCells => new(ActiveCells);

        public DisconnectedReason LastDisconnectedReason { get; set; }

        ReadOnlyList<PlayerId> IRelayClientNetworkThreadContext.AllPlayers
            => new(AllPlayers);

        ReadOnlyList<PlayerId> IRelayClientNetworkThreadContext.AreaPlayers
            => new(AreaPlayers);
    }

    // Proper implementations guaranteed to be thread-safe
    private readonly ILogger _logger;
    private readonly RpcContractRegistry _rpcContracts;
    private readonly NetworkSessionStats _netStats;
    private readonly Func<CancellationToken, Task> _waitWhenIdle;

    // Looking at the implementation it seems to be thread-safe for reading properties. Since it is accessed from
    // multiple threads, all properties should be assumed to be volatile, e.g. a list of peers may change between
    // one iteration and the next on the same thread.
    private readonly NetManager _client;

    // Only used to subscribe to events, only ever used on the main thread.
    private readonly EventBasedNetListener _listener;

    // Read-only value types, so thread safe
    private readonly string _host;
    private readonly int _port;
    private RelayConnectionOptions _options; // should be safe

    // NOTE: Stores data that can only be safely accessed from the network thread. It is disallowed to access any of
    // this state from other threads.
    private readonly NetworkThreadContext _netThreadContext = new();

    private readonly PendingActionUpdater<IRelayClientNetworkThreadContext> _scheduler;

    // NOTE: This gets assigned early on inside the `OnConnected` event handler. From that point on it is
    // readonly and immutable until the client disconnects. Since `PlayerId` for the client needs to be available
    public PlayerId? PlayerId
    {
        get
        {
            if (!RequestedConnect)
                return null;
            return _netThreadContext.PlayerId;
        }
    }

    private volatile bool _isRunning;
    private readonly ManualResetEventSlim _playerIdAssignedEvent = new();

    public bool RequestedConnect { get; private set; }
    public AreaId? RequestedAreaId { get; private set; }
    CellId[]? _requestedActiveCells;
    public ReadOnlyList<CellId>? RequestedActiveCells => _requestedActiveCells == null ? null : new (_requestedActiveCells.ToList()); //TO DO: replace ReadOnlyList with a new ReadOnlyArray class

    // NOTE: There is no `Connected` property because there is no conceivable way that could make reading it thread-safe.
    // Connection can be dropped at any time. Hence, if such property existed, reading from it on the main thread
    // would introduce a race condition each time.

    public event Action? OnStart;
    public event Action? OnRequestedStop;

    public event Action? OnRequestedConnect;
    public event Action<IRelayClientNetworkThreadContext, PlayerId, uint>? OnConnected;
    public event Action? OnRequestedDisconnect;
    public event Action<IRelayClientNetworkThreadContext>? OnDisconnected;

    public event Action<IRelayClientNetworkThreadContext, PlayerId>? OnOtherPlayerConnected;
    public event Action<IRelayClientNetworkThreadContext, PlayerId>? OnOtherPlayerDisconnected;
    public event Action<AreaId>? OnRequestedJoinArea;
    public event Action<ReadOnlyList<CellId>>? OnRequestedSetActiveCells;
    public event Action<IRelayClientNetworkThreadContext, FullAreaId>? OnJoinedArea;
    public event Action? OnRequestedLeaveArea;
    public event Action<IRelayClientNetworkThreadContext>? OnLeftArea;
    public event Action<IRelayClientNetworkThreadContext>? OnActiveCellsSet;
    public event Action<IRelayClientNetworkThreadContext, PlayerId>? OnOtherPlayerJoinedArea;
    public event Action<IRelayClientNetworkThreadContext, PlayerId>? OnOtherPlayerLeftArea;

    public event Action<int>? OnPingUpdated;

    // Added to on the game thread and invoked on the network thread, so a code's handlers are replaced whole rather than
    // changed in place
    private readonly ConcurrentDictionary<RelayMessageCode, MessageHandlers<Action<ServerEventHeader, NetDataReader>>> _serverHandlers = new();
    private readonly ConcurrentDictionary<RelayMessageCode, MessageHandlers<Action<CustomRelayEventHeader, NetDataReader>>> _clientHandlers = new();
    private MessageHandlers<Action<ServerEventHeader, NetDataReader>> _anyBuiltInHandlers;
    private MessageHandlers<Action<ServerEventHeader, NetDataReader>> _anyServerRpcHandlers;
    private MessageHandlers<Action<CustomRelayEventHeader, NetDataReader>> _anyClientRpcHandlers;

    private readonly ReceiveBufferLeakCheck _leakCheck;

    public void AddAnyBuiltInMessageHandler(Action<ServerEventHeader, NetDataReader> handler, bool takesOwnership)
        => _anyBuiltInHandlers = _anyBuiltInHandlers.Add(handler, takesOwnership);

    public void RemoveAnyBuiltInMessageHandler(Action<ServerEventHeader, NetDataReader> handler)
        => _anyBuiltInHandlers = _anyBuiltInHandlers.Remove(handler);

    public void AddAnyServerRpcMessageHandler(Action<ServerEventHeader, NetDataReader> handler, bool takesOwnership)
        => _anyServerRpcHandlers = _anyServerRpcHandlers.Add(handler, takesOwnership);

    public void RemoveAnyServerRpcMessageHandler(Action<ServerEventHeader, NetDataReader> handler)
        => _anyServerRpcHandlers = _anyServerRpcHandlers.Remove(handler);

    public void AddAnyClientRpcMessageHandler(Action<CustomRelayEventHeader, NetDataReader> handler, bool takesOwnership)
        => _anyClientRpcHandlers = _anyClientRpcHandlers.Add(handler, takesOwnership);

    public void RemoveAnyClientRpcMessageHandler(Action<CustomRelayEventHeader, NetDataReader> handler)
        => _anyClientRpcHandlers = _anyClientRpcHandlers.Remove(handler);

    public void AddBuiltInMessageHandler(RelayMessageCode eventCode, Action<ServerEventHeader, NetDataReader> handler, bool takesOwnership)
        => AddBuiltInMessageHandler(eventCode, eventCode, handler, takesOwnership);

    public void AddBuiltInMessageHandler(RelayMessageCode minEventCode, RelayMessageCode maxEventCode, Action<ServerEventHeader, NetDataReader> handler, bool takesOwnership)
    {
        RequireBuiltIn(minEventCode, maxEventCode);
        AddHandler(_serverHandlers, minEventCode, maxEventCode, handler, takesOwnership);
    }

    public void RemoveBuiltInMessageHandler(RelayMessageCode eventCode, Action<ServerEventHeader, NetDataReader> handler)
        => RemoveBuiltInMessageHandler(eventCode, eventCode, handler);

    public void RemoveBuiltInMessageHandler(RelayMessageCode minEventCode, RelayMessageCode maxEventCode, Action<ServerEventHeader, NetDataReader> handler)
    {
        RequireBuiltIn(minEventCode, maxEventCode);
        RemoveHandler(_serverHandlers, minEventCode, maxEventCode, handler);
    }

    public void AddServerRpcMessageHandler(RelayMessageCode eventCode, Action<ServerEventHeader, NetDataReader> handler, bool takesOwnership)
        => AddServerRpcMessageHandler(eventCode, eventCode, handler, takesOwnership);

    public void AddServerRpcMessageHandler(RelayMessageCode minEventCode, RelayMessageCode maxEventCode, Action<ServerEventHeader, NetDataReader> handler, bool takesOwnership)
    {
        RequireCustom(minEventCode, maxEventCode);
        AddHandler(_serverHandlers, minEventCode, maxEventCode, handler, takesOwnership);
    }

    public void RemoveServerRpcMessageHandler(RelayMessageCode eventCode, Action<ServerEventHeader, NetDataReader> handler)
        => RemoveServerRpcMessageHandler(eventCode, eventCode, handler);

    public void RemoveServerRpcMessageHandler(RelayMessageCode minEventCode, RelayMessageCode maxEventCode, Action<ServerEventHeader, NetDataReader> handler)
    {
        RequireCustom(minEventCode, maxEventCode);
        RemoveHandler(_serverHandlers, minEventCode, maxEventCode, handler);
    }

    public void AddClientRpcMessageHandler(RelayMessageCode eventCode, Action<CustomRelayEventHeader, NetDataReader> handler, bool takesOwnership)
        => AddClientRpcMessageHandler(eventCode, eventCode, handler, takesOwnership);

    public void AddClientRpcMessageHandler(RelayMessageCode minEventCode, RelayMessageCode maxEventCode, Action<CustomRelayEventHeader, NetDataReader> handler, bool takesOwnership)
    {
        RequireCustom(minEventCode, maxEventCode);
        AddHandler(_clientHandlers, minEventCode, maxEventCode, handler, takesOwnership);
    }

    public void RemoveClientRpcMessageHandler(RelayMessageCode eventCode, Action<CustomRelayEventHeader, NetDataReader> handler)
        => RemoveClientRpcMessageHandler(eventCode, eventCode, handler);

    public void RemoveClientRpcMessageHandler(RelayMessageCode minEventCode, RelayMessageCode maxEventCode, Action<CustomRelayEventHeader, NetDataReader> handler)
    {
        RequireCustom(minEventCode, maxEventCode);
        RemoveHandler(_clientHandlers, minEventCode, maxEventCode, handler);
    }

    private static void AddHandler<THandler>(
        ConcurrentDictionary<RelayMessageCode, MessageHandlers<THandler>> handlers, RelayMessageCode min, RelayMessageCode max,
        THandler handler, bool takesOwnership)
        where THandler : Delegate
    {
        var alone = default(MessageHandlers<THandler>).Add(handler, takesOwnership);
        // Counted as int: the last code is ushort.MaxValue, and a ushort counter would wrap past it forever
        for (var code = (int)min; code <= (int)max; code++)
            handlers[(RelayMessageCode)code] = handlers.TryGetValue((RelayMessageCode)code, out var existing)
                ? existing.Add(handler, takesOwnership)
                : alone;
    }

    private static void RemoveHandler<THandler>(
        ConcurrentDictionary<RelayMessageCode, MessageHandlers<THandler>> handlers, RelayMessageCode min, RelayMessageCode max, THandler handler)
        where THandler : Delegate
    {
        for (var value = (int)min; value <= (int)max; value++)
        {
            var code = (RelayMessageCode)value;

            if (!handlers.TryGetValue(code, out var existing))
                continue;

            var remaining = existing.Remove(handler);
            if (remaining.IsEmpty)
                handlers.TryRemove(code, out _);
            else
                handlers[code] = remaining;
        }
    }

    private static void RequireBuiltIn(RelayMessageCode min, RelayMessageCode max)
    {
        if (min < RelayMessageCode.MinBuiltInEvent || max > RelayMessageCode.MaxBuiltInEvent || min > max)
            throw new ArgumentOutOfRangeException(
                nameof(min), $"Built-in codes run from {nameof(RelayMessageCode.MinBuiltInEvent)} to "
                             + $"{nameof(RelayMessageCode.MaxBuiltInEvent)}; got {min} to {max}.");
    }

    private static void RequireCustom(RelayMessageCode min, RelayMessageCode max)
    {
        if (min < RelayMessageCode.MinAnyCustomEvent || min > max)
            throw new ArgumentOutOfRangeException(
                nameof(min), $"Mod codes start at {nameof(RelayMessageCode.MinAnyCustomEvent)}; got {min} to {max}.");
    }

    // False when nothing handles the message, and the reader is still the caller's
    private bool InvokeServerHandlers(RelayMessageCode code, NetDataReader reader)
    {
        var header = new ServerEventHeader(code, Api.Idents.PlayerId.Server);
        var any = code <= RelayMessageCode.MaxBuiltInEvent ? _anyBuiltInHandlers : _anyServerRpcHandlers;
        _serverHandlers.TryGetValue(code, out var handlers);

        return InvokeHandlers(handlers, any, code, header, reader);
    }

    private bool InvokeClientHandlers(CustomRelayEventHeader header, NetDataReader reader)
    {
        _clientHandlers.TryGetValue(header.EventCode, out var handlers);

        return InvokeHandlers(handlers, _anyClientRpcHandlers, header.EventCode, header, reader);
    }

    private bool InvokeHandlers<THeader>(
        MessageHandlers<Action<THeader, NetDataReader>> ofCode, MessageHandlers<Action<THeader, NetDataReader>> ofAny,
        RelayMessageCode code, THeader header, NetDataReader reader)
    {
        if (ofCode.IsEmpty && ofAny.IsEmpty)
            return false;

        MessageHandlers<Action<THeader, NetDataReader>>.Invoke(
            ofCode, ofAny, reader, code, header, static (handler, header0, reader0) => handler(header0, reader0), _logger);
        return true;
    }

    public event Action<IRelayClientNetworkThreadContext>? OnClientUpdate;

    /// <summary>How long a stall is tolerated while one is expected. Bounded, so a transition that
    /// never finishes still gets noticed, just later than usual.</summary>
    private const int ExpectedStallDisconnectTimeoutMs = 60_000;

    /// <summary>Silence short enough to mean packets are flowing again. One ping interval, so it
    /// clears as soon as the peer is genuinely talking to us.</summary>
    private const int TrafficResumedSilenceMs = 1000;

    /// <summary>How long to keep waiting for traffic after a stall ends. If nothing arrives by
    /// then the connection really is gone, so hand the timeout back and let it say so.</summary>
    private const int TrafficResumeGraceMs = 10_000;

    private readonly int _configuredDisconnectTimeoutMs;

    /// <summary>Set from the user thread, read by the network loop.</summary>
    private volatile bool _restoreDisconnectTimeoutPending;

    /// <summary>Monotonic clock for the grace period above.</summary>
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private long _stallEndedAtMs;

    public NetPeer? Server => _client.FirstPeer;

    public PendingActionScheduler<IRelayClientNetworkThreadContext> Scheduler
        => _scheduler;

    /// <param name="offsets">The codes this client's mods were given, which say which are relayed between clients.</param>
    /// <param name="waitWhenIdle">What the network loop awaits after a pass that had nothing scheduled.</param>
    public RelayClient(
        string host,
        int port,
        RelayConnectionOptions options,
        NetworkSessionStats netStats,
        RpcContractRegistry rpcContracts,
        Func<CancellationToken, Task> waitWhenIdle,
        ILogger logger,
        bool noDisconnect)
    {
        _logger = logger;
        _leakCheck = new ReceiveBufferLeakCheck(logger);
        _rpcContracts = rpcContracts;
        _netStats = netStats;
        _waitWhenIdle = waitWhenIdle;

        _options = options;
        _host = host;
        _port = port;
        _scheduler = new PendingActionUpdater<IRelayClientNetworkThreadContext>(_netThreadContext, _logger);

        _listener = new EventBasedNetListener();
        _listener.NetworkReceiveEvent += OnListenerNetworkReceiveEvent;
        _listener.NetworkLatencyUpdateEvent += OnNetworkLatencyUpdateEvent;
        _listener.PeerDisconnectedEvent += OnPeerDisconnectedEvent;

        _client = new NetManager(_listener)
        {
            // A message belongs to the handler it is given to, which releases it, maybe after the receive callback returned
            AutoRecycle = false,
            EnableStatistics = true,
            UnsyncedEvents = true,
        };

        if (noDisconnect)
        {
            _configuredDisconnectTimeoutMs = 3600_000;
            _client.DisconnectOnUnreachable = false;
        }
        else
        {
            _configuredDisconnectTimeoutMs = 5000;
            _client.DisconnectOnUnreachable = true;
        }

        _client.DisconnectTimeout = _configuredDisconnectTimeoutMs;
    }

    /// <summary>
    /// Raises the disconnect timeout while a known stall is in flight, so the stall does not count
    /// against it. Paired with <see cref="EndExpectedStall" />.
    /// </summary>
    public void BeginExpectedStall()
    {
        _restoreDisconnectTimeoutPending = false;
        _client.DisconnectTimeout = Math.Max(_configuredDisconnectTimeoutMs, ExpectedStallDisconnectTimeoutMs);
    }

    /// <summary>
    /// Ends the window opened by <see cref="BeginExpectedStall" />.
    /// </summary>
    public void EndExpectedStall()
    {
        _stallEndedAtMs = _clock.ElapsedMilliseconds;
        _restoreDisconnectTimeoutPending = true;
    }

    /// <remarks>
    /// The silence counter only advances while the network loop runs, so right after a stall it is
    /// still catching up on the time that passed. Restoring then would re-arm the short timeout on
    /// a peer that is already most of the way through it, and the next tick would report a timeout
    /// on a connection that is actually fine. So wait for a packet to prove traffic is flowing.
    /// </remarks>
    private void RestoreDisconnectTimeoutWhenTrafficResumes()
    {
        if (!_restoreDisconnectTimeoutPending)
        {
            return;
        }

        // No peer means there is nothing left for the timeout to disconnect, so it is safe either way.
        var peer = _client.FirstPeer;
        if (peer != null && peer.TimeSinceLastPacket > TrafficResumedSilenceMs)
        {
            if (_clock.ElapsedMilliseconds - _stallEndedAtMs < TrafficResumeGraceMs)
            {
                return;
            }

            _logger.LogWarning("No traffic for {Silence} ms after the stall ended, restoring the disconnect timeout anyway", peer.TimeSinceLastPacket);
        }

        _restoreDisconnectTimeoutPending = false;
        _client.DisconnectTimeout = _configuredDisconnectTimeoutMs;
        _logger.LogDebug("Disconnect timeout restored to {Timeout} ms", _configuredDisconnectTimeoutMs);
    }

    public void Dispose()
    {
        if (_isRunning)
        {
            Stop();
        }

        _listener.PeerDisconnectedEvent -= OnPeerDisconnectedEvent;
        _listener.NetworkLatencyUpdateEvent -= OnNetworkLatencyUpdateEvent;
        _listener.NetworkReceiveEvent -= OnListenerNetworkReceiveEvent;
    }

    public int GetMaxPacketSize(DeliveryMethod deliveryMethod)
    {
        return Server?.GetMaxSinglePacketSize(deliveryMethod) ?? 1300;
    }

    public void Start()
    {
        if (_isRunning)
        {
            _logger.LogWarning("Relay client is already running");
            return;
        }

        _isRunning = true;

        OnStart?.Invoke();

        _logger.LogDebug("Starting on {Host}:{Port}...", _host, _port);
        _client.Start();
        _logger.LogDebug("Started on {Host}:{Port}", _host, _port);
    }

    public async Task RunAsync(CancellationToken token)
    {
        if (!_isRunning)
        {
            _logger.LogError("Relay client is not running");
            return;
        }

        await Task.Yield();
        _scheduler.SetThread(Thread.CurrentThread);

        while (!token.IsCancellationRequested)
        {
            try
            {
                _client.PollEvents();

                RestoreDisconnectTimeoutWhenTrafficResumes();

                OnClientUpdate?.Invoke(_netThreadContext);

                var hadPendingActions = _scheduler.Update();
                _client.TriggerUpdate();

                if (!hadPendingActions)
                {
                    await _waitWhenIdle(token);
                }
            }
            catch (OperationCanceledException ex)
            {
                _logger.LogWarning(ex, "Client loop was cancelled");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unhandled exception in client thread");
            }
        }

        // By the loop itself, which may still be running when another thread calls Stop
        _scheduler.SetThread(null);
    }

    public void Stop()
    {
        if (!_isRunning)
        {
            _logger.LogWarning("Relay client is not running");
            return;
        }

        _isRunning = false;

        _logger.LogDebug("Stopping on {Host}:{Port}...", _host, _port);

        OnRequestedStop?.Invoke();

        // NOTE: `OnDisconnected` will be called by LiteNetLib when the client is disconnected.
        _client.DisconnectAll();
        _client.PollEvents();

        _client.Stop();

        // NOTE: It is possible that the client requests a disconnect, and simultaneously the server disconnects
        // from the client forcefully. In that case the corresponding `OnDisconnected` event will not be fired.
        if (_netThreadContext.LastDisconnectedReason != DisconnectedReason.ClientDisconnected)
        {
            _logger.LogWarning("Already disconnected: {Reason}", _netThreadContext.LastDisconnectedReason);
        }

        _logger.LogDebug("Stopped on {Host}:{Port}", _host, _port);
    }

    public void RequestConnect()
    {
        if (RequestedConnect)
        {
            _logger.LogWarning("Relay client is already connecting");
            return;
        }

        RequestedConnect = true;

        _logger.LogInformation("Connecting on {Host}:{Port}...", _host, _port);

        OnRequestedConnect?.Invoke();

        var writer = new NetDataWriter();
        _options.Serialize(writer);
        _client.Connect(_host, _port, writer);

        _playerIdAssignedEvent.Wait(Constants.ClientConnectionTimeoutMs);

        if (_netThreadContext.PlayerId == null)
        {
            _logger.LogError("Failed to assign PlayerId within {Timeout} ms", Constants.ClientConnectionTimeoutMs);
            OnDisconnected?.Invoke(_netThreadContext);
        }
    }

    public void RequestDisconnect()
    {
        if (!RequestedConnect)
        {
            _logger.LogWarning("Relay client is already disconnecting");
            return;
        }

        RequestedConnect = false;

        _logger.LogInformation("Explicitly disconnecting from {Host}:{Port}", _host, _port);

        OnRequestedDisconnect?.Invoke();

        _client.DisconnectAll();

        _playerIdAssignedEvent.Reset();
    }

    public void RequestReconnect()
    {
        RequestDisconnect();
        RequestConnect();
    }

    public void RequestJoinArea(AreaId areaId)
    {
        if (!RequestedConnect)
        {
            _logger.LogError("Relay client is not connected to the server");
            return;
        }

        if (RequestedAreaId != null)
        {
            _logger.LogWarning("Already requested to join a different area {AreaId}", RequestedAreaId.Value);
            RequestLeaveArea();
        }

        if (RequestedAreaId == areaId)
        {
            _logger.LogWarning("Already requested to join area {AreaId}", areaId);
            return;
        }

        RequestedAreaId = areaId;

        var playerId = PlayerId;
        if (playerId == null)
        {
            _logger.LogError("PlayerId cannot be null");
            return;
        }

        var writer = new NetDataWriter();
        writer.PutMessageCode(RelayMessageCode.RequestAreaEvent);
        writer.Put(playerId.Value);
        writer.Put(true); // Request joining area event
        areaId.Serialize(writer);
        OnRequestedJoinArea?.Invoke(areaId);
        SendRawMessage(writer, DeliveryMethod.ReliableOrdered);
    }

    public void RequestSetActiveCells(IEnumerable<CellId> cellIds)
    {
        if (!RequestedConnect)
        {
            _logger.LogError("Relay client is not connected to the server");
            return;
        }

        if (_requestedActiveCells != null)
        {
            _logger.LogError("Already requested to set active cells.");
            return;
        }

        _requestedActiveCells = cellIds.ToArray();

        var playerId = PlayerId;
        if (playerId == null)
        {
            _logger.LogError("PlayerId cannot be null");
            return;
        }

        var writer = new NetDataWriter();
        writer.PutMessageCode(RelayMessageCode.RequestSetActiveCellsEvent);
        writer.Put(playerId.Value);
        writer.PutArray(_requestedActiveCells);
        OnRequestedSetActiveCells?.Invoke(new ReadOnlyList<CellId>([.. _requestedActiveCells]));
        SendRawMessage(writer, DeliveryMethod.ReliableOrdered);
    }

    public void RequestLeaveArea()
    {
        if (!RequestedConnect)
        {
            _logger.LogError("Relay client is not connected to the server");
            return;
        }

        if (RequestedAreaId == null)
        {
            _logger.LogWarning("Already requested to leave area");
            return;
        }

        RequestedAreaId = null;

        var playerId = PlayerId;
        if (playerId == null)
        {
            _logger.LogError("PlayerId cannot be null");
            return;
        }

        var writer = new NetDataWriter();
        writer.PutMessageCode(RelayMessageCode.RequestAreaEvent);
        writer.Put(playerId.Value);
        writer.Put(false); // Request leaving area event
        OnRequestedLeaveArea?.Invoke();
        SendRawMessage(writer, DeliveryMethod.ReliableOrdered);
    }

    public void SendRawMessage(NetDataWriter writer, DeliveryMethod deliveryMethod)
    {
        Server?.SendImmediately(writer, deliveryMethod);
        var ev = writer.Data[0];
        AppendToSentStats((RelayMessageCode)ev, writer.Length);
    }

    public void SendMessage(RelayMessage message)
    {
        Server?.SendImmediately(message.Writer, message.DeliveryMethod);
        AppendToSentStats(message.EventCode, message.Writer.Length);
    }

    public void SendMessageToServer<T>(RelayMessageCode eventCode, T data, DeliveryMethod deliveryMethod) where T : INetSerializable
    {
        var message = RelayMessage.ToServer(eventCode, deliveryMethod);
        data.Serialize(message.Writer);
        SendMessage(message);
    }

    private readonly ConcurrentDictionary<RelayMessageCode, (long Count, long Bytes)> _statsSent = new();
    private readonly ConcurrentDictionary<RelayMessageCode, (long Count, long Bytes)> _statsRecv = new();

    private void AppendToSentStats(RelayMessageCode ev, long bytesSent)
    {
        _statsSent.AddOrUpdate(ev, (1, bytesSent), (_, data) => (data.Count + 1, data.Bytes + bytesSent));
    }

    private void AppendToRecvStats(RelayMessageCode ev, long bytesRecv)
    {
        _statsRecv.AddOrUpdate(ev, (1, bytesRecv), (_, data) => (data.Count + 1, data.Bytes + bytesRecv));
    }

    private void ClearSession()
    {
        _netThreadContext.ActiveCells.Clear();
        _netThreadContext.CurrentAreaId = null;
        _netThreadContext.IsConnected = false;
        _netThreadContext.AllPlayers.Clear();
        _netThreadContext.AreaPlayers.Clear();
    }

    private void OnListenerNetworkReceiveEvent(NetPeer peer, NetPacketReader reader, byte channel, DeliveryMethod deliverymethod)
    {
        var stillOurs = true;

        try
        {
            _leakCheck.OnReceived(reader);
            stillOurs = !Receive(peer, reader);
        }
        finally
        {
            if (stillOurs)
                reader.Release();
        }
    }

    // True when a handler was given the message, and owns it from then on
    private bool Receive(NetPeer peer, NetPacketReader reader)
    {
        // LiteNetLib still delivers what the server sent before it heard of our disconnect. The session was already
        // cleared, on the thread that disconnected, so applying it would leak into the next session.
        if (peer.ConnectionState is ConnectionState.ShutdownRequested or ConnectionState.Disconnected)
            return false;

        var eventCode = reader.GetMessageCode();
        AppendToRecvStats(eventCode, reader.UserDataSize);

        switch (eventCode)
        {
            case RelayMessageCode.HandshakeConnected:
            {
                var reconnectTicket = reader.Get<ConnectionTicket>();
                var playerId = reader.Get<PlayerId>();
                var nextId = reader.GetUInt();
                if (_netThreadContext.PlayerId != null && _netThreadContext.PlayerId != playerId)
                {
                    _logger.LogError("Missing handshake for player {PlayerId} but already assigned {AssignedPlayerId}", playerId, _netThreadContext.PlayerId);
                }

                // Cleared again: a disconnect on another thread may have cleared the last session while one of its
                // messages was being handled here, which then put its change back. The receive thread is the only one
                // that handles messages, so none of the last session's can follow.
                ClearSession();
                _netThreadContext.PlayerId = playerId;
                _netThreadContext.AllPlayers.Add(playerId);
                _netThreadContext.IsConnected = true;

                _playerIdAssignedEvent.Set();

                var otherPlayerCount = reader.GetInt();
                for (var i = 0; i < otherPlayerCount; i++)
                {
                    var otherPlayerId = reader.Get<PlayerId>();
                    if (!_netThreadContext.AllPlayers.Contains(otherPlayerId))
                    {
                        _netThreadContext.AllPlayers.Add(otherPlayerId);
                    }
                    else
                    {
                        _logger.LogError("Received handshake for player {PlayerId} that already is marked as connected", otherPlayerId);
                    }
                }

                _logger.LogInformation("Assigned Actor ID {PlayerId}", playerId);
                _logger.LogDebug("Next available NetworkId is {NextNetworkId}", nextId);

                _options.Ticket = reconnectTicket;

                OnConnected?.Invoke(_netThreadContext, playerId, nextId);
                break;
            }
            case RelayMessageCode.AreaEvent:
            {
                var playerId = reader.Get<PlayerId>();
                var isJoining = reader.GetBool();
                if (isJoining)
                {
                    if (_netThreadContext.PlayerId == null)
                    {
                        _logger.LogError("Received handshake for joining area {AreaId} by player {PlayerId} but PlayerId is not set", playerId, _netThreadContext.PlayerId);
                        break;
                    }

                    if (playerId != PlayerId)
                    {
                        _logger.LogError("Received handshake for player {PlayerId} but expected {ExpectedPlayerId}", playerId, PlayerId);
                        break;
                    }

                    if (_netThreadContext.CurrentAreaId != null)
                    {
                        _logger.LogError("Received handshake for joining area {AreaId} by player {PlayerId} but already in area {CurrentArea}", playerId, _netThreadContext.PlayerId, _netThreadContext.CurrentAreaId);
                        break;
                    }

                    var areaId = reader.Get<FullAreaId>();

                    _logger.LogInformation("NETWORK JOINING {AreaId} by player {PlayerId}", areaId, playerId);

                    _netThreadContext.CurrentAreaId = areaId;
                    _netThreadContext.AreaPlayers.Clear();
                    _netThreadContext.AreaPlayers.Add(playerId);

                    var playerInAreaCount = reader.GetUShort();

                    for (var i = 0; i < playerInAreaCount; i++)
                    {
                        var otherPlayerId = reader.Get<PlayerId>();
                        _netThreadContext.AreaPlayers.Add(otherPlayerId);
                    }

                    OnJoinedArea?.Invoke(_netThreadContext, areaId);
                }
                else
                {
                    if (_netThreadContext.PlayerId == null)
                    {
                        _logger.LogError("Received handshake for leaving area by player {PlayerId} but PlayerId is not set", playerId);
                        break;
                    }

                    if (playerId != PlayerId)
                    {
                        _logger.LogError("Received handshake for player {PlayerId} but expected {ExpectedPlayerId}", playerId, PlayerId);
                        break;
                    }

                    if (_netThreadContext.CurrentAreaId == null)
                    {
                        _logger.LogError("Received handshake for leaving area by player {PlayerId} but not in any area", playerId);
                        break;
                    }

                    _netStats.DumpToLog(_logger);
                    OnLeftArea?.Invoke(_netThreadContext);

                    _logger.LogInformation("NETWORK LEAVING {AreaId} by player {PlayerId}", _netThreadContext.CurrentAreaId, playerId);

                    _netThreadContext.CurrentAreaId = null;
                    _netThreadContext.AreaPlayers.Remove(playerId);
                    _netThreadContext.ActiveCells.Clear();
                    _requestedActiveCells = null;
                }

                break;
            }
            case RelayMessageCode.OtherPlayerConnectionEvent:
            {
                var playerId = reader.Get<PlayerId>();
                var isConnecting = reader.GetBool();
                if (isConnecting)
                {
                    if (!_netThreadContext.AllPlayers.Contains(playerId))
                    {
                        _netThreadContext.AllPlayers.Add(playerId);
                        OnOtherPlayerConnected?.Invoke(_netThreadContext, playerId);
                    }
                    else
                    {
                        _logger.LogError("Player connected event for player {PlayerId} that already is marked as connected", playerId);
                    }
                }
                else
                {
                    if (_netThreadContext.AllPlayers.Contains(playerId))
                    {
                        if (_netThreadContext.AreaPlayers.Contains(playerId))
                        {
                            _logger.LogInformation("Player disconnected event for player {PlayerId} that is still in the area", playerId);
                            _netThreadContext.AreaPlayers.Remove(playerId);
                        }

                        OnOtherPlayerDisconnected?.Invoke(_netThreadContext, playerId);
                        _netThreadContext.AllPlayers.Remove(playerId);
                    }
                    else
                    {
                        _logger.LogError("Player disconnected event for player {PlayerId} that already is marked as NOT connected", playerId);
                    }
                }

                break;
            }
            case RelayMessageCode.OtherPlayerAreaEvent:
            {
                var playerId = reader.Get<PlayerId>();
                var isJoining = reader.GetBool();
                if (isJoining)
                {
                    if (_netThreadContext.CurrentAreaId == null)
                    {
                        _logger.LogError("Received area event for player {PlayerId} but current area is not set", playerId);
                        break;
                    }

                    if (!_netThreadContext.AreaPlayers.Contains(playerId))
                    {
                        _netThreadContext.AreaPlayers.Add(playerId);
                        OnOtherPlayerJoinedArea?.Invoke(_netThreadContext, playerId);
                    }
                    else
                    {
                        _logger.LogError("Player joined area event for player {PlayerId} that already is marked as in the area", playerId);
                    }
                }
                else
                {
                    if (_netThreadContext.AreaPlayers.Contains(playerId))
                    {
                        OnOtherPlayerLeftArea?.Invoke(_netThreadContext, playerId);
                        _netThreadContext.AreaPlayers.Remove(playerId);
                    }
                    else
                    {
                        _logger.LogError("Player left area event for player {PlayerId} that already is marked as NOT in the area", playerId);
                    }
                }

                break;
            }
            case RelayMessageCode.RequestSetActiveCellsEvent:
            {
                var playerId = reader.Get<PlayerId>();

                if (_netThreadContext.PlayerId == null)
                {
                    _logger.LogError("Received RequestSetActiveCellsEvent but PlayerId is not set");
                    break;
                }

                if (playerId != PlayerId)
                {
                    _logger.LogError("Received RequestSetActiveCellsEvent for player {PlayerId} but expected {ExpectedPlayerId}", playerId, PlayerId);
                    break;
                }

                var cellIds = reader.GetArray<CellId>();

                _netThreadContext.ActiveCells.Clear();
                if (cellIds != null)
                {
                    foreach (var cellId in cellIds)
                        _netThreadContext.ActiveCells.Add(cellId);
                }

                _logger.LogInformation("NETWORK SET ACTIVE CELLS count: {CellCount} for player {PlayerId}", _netThreadContext.ActiveCells.Count, playerId);

                // Raised before the request is cleared, so ClientState shows the cells as pending throughout.
                OnActiveCellsSet?.Invoke(_netThreadContext);
                _requestedActiveCells = null;
                break;
            }
            default:
            {
                if (eventCode <= RelayMessageCode.MaxBuiltInEvent)
                {
                    if (InvokeServerHandlers(eventCode, reader))
                        return true;

                    _logger.LogError("Unhandled built-in code: {Code}", eventCode);
                    return false;
                }

                if (_rpcContracts.IsRelayedBetweenClients(eventCode))
                {
                    if (InvokeClientHandlers(reader.GetCustomRelayEventHeader(eventCode), reader))
                        return true;

                    _logger.LogError("Unhandled client RPC code: {Code}", eventCode);
                    return false;
                }

                if (InvokeServerHandlers(eventCode, reader))
                    return true;

                _logger.LogError("Unhandled server RPC code: {Code}", eventCode);
                return false;
            }
        }

        return false;
    }

    private readonly object _statLock = new();
    private long _lastBytesReceived;
    private long _lastBytesSent;
    private readonly DateTimeOffset _processStart = DateTimeOffset.Now;
    private DateTimeOffset _lastStatCheck = DateTimeOffset.Now;

    private int _pingCount;
    private long _lastPacketLoss;
    private long _lastPacketsSent;
    private int _packetLossPercent;

    /// <inheritdoc />
    public int PacketLossPercent => Volatile.Read(ref _packetLossPercent);

    private void OnNetworkLatencyUpdateEvent(NetPeer peer, int _)
    {
        var rtt = peer.RoundTripTime;

        UpdatePacketLoss();
        _netStats.AddPing(rtt);
        OnPingUpdated?.Invoke(rtt);

        // NOTE: We need to read this once so that it is atomic
        var bytesReceived = _client.Statistics.BytesReceived;
        var bytesSent = _client.Statistics.BytesSent;

        long dRecv;
        long dSent;
        TimeSpan delta;

        // NOTE: There's no atomic way of assigning DateTimeOffset which is wider than 8 bytes and therefore
        // cannot rely on atomicity of single assignments. Therefore we opt in for an explicit lock here.
        lock (_statLock)
        {
            dRecv = bytesReceived - _lastBytesReceived;
            _lastBytesReceived = bytesReceived;

            dSent = bytesSent - _lastBytesSent;
            _lastBytesSent = bytesSent;

            var now = DateTimeOffset.Now;
            delta = now - _lastStatCheck;

            _lastStatCheck = now;

            _netStats.UpdateTransfer(_client.Statistics, (now - _processStart).TotalSeconds);
        }

        if (_pingCount % 10 == 0)
        {
            // print avg recv and sent over the delta time
            var avgRecv = (long)(dRecv / delta.TotalSeconds);
            var avgSent = (long)(dSent / delta.TotalSeconds);
            var packetLoss = _client.Statistics.PacketLoss;

            var sent = _client.Statistics.PacketsSent;
            _logger.LogDebug("Avg recv: {Recv} B/s, Avg sent: {Sent} B/s, Lost: {Loss} / Sent: {SentPackets}, RTT: {} ms", avgRecv, avgSent, packetLoss, sent, rtt);
        }

        _pingCount++;
    }
    
    private void UpdatePacketLoss()
    {
        var packetLoss = _client.Statistics.PacketLoss;
        var packetsSent = _client.Statistics.PacketsSent;

        var lostDelta = packetLoss - _lastPacketLoss;
        var sentDelta = packetsSent - _lastPacketsSent;

        _lastPacketLoss = packetLoss;
        _lastPacketsSent = packetsSent;

        var percent = sentDelta > 0 ? (int)(100 * lostDelta / sentDelta) : 0;
        Volatile.Write(ref _packetLossPercent, percent < 0 ? 0 : percent);
    }

    // NOTE: This indicates getting disconnected from the server, not other peers getting disconnected
    private void OnPeerDisconnectedEvent(NetPeer peer, DisconnectInfo info)
    {
        _logger.LogInformation("Disconnected from server: {Reason}", info.Reason);

        ClearSession();
        _requestedActiveCells = null;
        // NOTE: `PlayerId` is not reset! Changing `PlayerId` here would introduce race conditions for the users of
        // this property on the main thread.

        if (info.Reason == DisconnectReason.DisconnectPeerCalled)
        {
            _netThreadContext.LastDisconnectedReason = DisconnectedReason.ClientDisconnected;
        }
        else if (info.Reason == DisconnectReason.Timeout)
        {
            _netThreadContext.LastDisconnectedReason = DisconnectedReason.Timeout;
        }
        else if (info.AdditionalData.TryGetByte(out var b))
        {
            _netThreadContext.LastDisconnectedReason = (DisconnectedReason)b;
            _logger.LogWarning("Disconnected from server with reason: {Reason}", _netThreadContext.LastDisconnectedReason);
        }

        // Without data from the server the reader is empty, and LiteNetLib takes it back itself
        if (!info.AdditionalData.IsNull)
            info.AdditionalData.Release();

        OnDisconnected?.Invoke(_netThreadContext);
    }

    public void LogEventStats()
    {
        foreach (var kvp in _statsSent.OrderByDescending(x => x.Value))
        {
            _logger.LogDebug("Event {Event}: sent {Bytes} B, avg {Average} B", kvp.Key, kvp.Value.Bytes, kvp.Value.Bytes / kvp.Value.Count);
        }

        _logger.LogTrace("----------------------------------------");
        foreach (var kvp in _statsRecv.OrderByDescending(x => x.Value))
        {
            _logger.LogDebug("Event {Event}: recv {Bytes} B, avg {Average} B", kvp.Key, kvp.Value.Bytes, kvp.Value.Bytes / kvp.Value.Count);
        }
    }
}
