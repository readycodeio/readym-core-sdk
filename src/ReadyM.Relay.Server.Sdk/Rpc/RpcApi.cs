using System.ComponentModel;
using System.Runtime.InteropServices;
using LiteNetLib;
using LiteNetLib.Utils;
using Microsoft.Extensions.Logging;
using ReadyM.Api.Idents;
using ReadyM.Api.Interop;
using ReadyM.Api.Multiplayer;
using ReadyM.Api.Multiplayer.ConflictResolution;
using ReadyM.Api.Multiplayer.Interop;
using ReadyM.Api.Multiplayer.Protocol;
using ReadyM.Api.Multiplayer.Protocol.Enums;
using ReadyM.Native.Container;
using ReadyM.Relay.Server.Sdk.Interop;

namespace ReadyM.Relay.Server.Sdk.Rpc;

/// <summary>
/// Low-level API for handling RPC messages in the ReadyM Relay Server SDK.
/// <para>
/// Thread affinity: used from the mod API's thread, the init thread until the relay loop starts and then the world
/// thread; its handlers run on the world thread; disposed on the stopping thread after the loop thread is joined.
/// </para>
/// </summary>
/// <exclude />
[EditorBrowsable(EditorBrowsableState.Never)]
public class RpcApi : IDisposable
{
    // --- [OWNED] the init thread until the relay loop starts, then the world thread ----------------------------------
    // NO LOCK: the relay loop's thread starts after initialization ends and is joined before Dispose runs, so one
    // thread at a time touches these.

    private readonly AddServerRpcMessageHandlerDelegate _addServerRpcMessageHandler;
    private readonly RemoveServerRpcMessageHandlerDelegate _removeServerRpcMessageHandler;
    private readonly SendToOneDelegate _sendToOne;
    private readonly NameMessageCodeDelegate _nameMessageCode;

    private readonly INetworkTime _netTime;
    private readonly IChangeTrackingStore _changeTracking;
    private readonly Dictionary<Delegate, ServerRpcHandlerDelegate> _pinnedDelegates = new();
    private readonly PinnedDelegateStore _pinnedDelegateStore;
    // A code once per time it was added, as the relay holds it
    private readonly Dictionary<Delegate, List<RelayMessageCode>> _toCode = new();

    // Set by Dispose; every member that reaches the relay or the pins throws from then on
    private bool _disposed;

    // --- END [OWNED] -------------------------------------------------------------------------------------------------

    internal RpcApi(RpcApiPointers pointers, INetworkTime netTime, IChangeTrackingStore changeTracking, ILogger logger)
    {
        _pinnedDelegateStore = new PinnedDelegateStore(logger);
        _netTime = netTime;
        _changeTracking = changeTracking;
        _addServerRpcMessageHandler = Marshal.GetDelegateForFunctionPointer<AddServerRpcMessageHandlerDelegate>(pointers.AddServerRpcMessageHandler);
        _removeServerRpcMessageHandler = Marshal.GetDelegateForFunctionPointer<RemoveServerRpcMessageHandlerDelegate>(pointers.RemoveServerRpcMessageHandler);
        _sendToOne = Marshal.GetDelegateForFunctionPointer<SendToOneDelegate>(pointers.SendToOne);
        _nameMessageCode = Marshal.GetDelegateForFunctionPointer<NameMessageCodeDelegate>(pointers.NameMessageCode);
    }

    /// <summary>
    /// Unpins the handlers still added. Its owner disposes it on the stopping thread after the relay loop has stopped and
    /// the mods' handlers removed theirs.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _pinnedDelegateStore.Dispose();
        _pinnedDelegates.Clear();
        _toCode.Clear();
    }

    /// <summary>Tells the relay what a code is called, for its metrics.</summary>
    internal void NameMessageCode(RelayMessageCode code, string name)
    {
        ThrowIfDisposed();
        _nameMessageCode(code, new NativeString256(name, false));
    }

    private void ThrowIfDisposed()
        => ObjectDisposedException.ThrowIf(_disposed, this);

    /// <exclude/>
    public void AddServerRpcMessageHandler(RelayMessageCode eventCode, Action<ServerEventHeader, NetDataReader> handler)
        => Add(eventCode, handler, (header, _, reader) => handler(header, reader));

    /// <exclude/>
    /// <summary>A handler that gets the sender's current dimension with each message.</summary>
    public void AddServerRpcMessageHandler(
        RelayMessageCode eventCode, Action<ServerEventHeader, DimensionId, NetDataReader> handler)
        => Add(eventCode, handler, handler);

    /// <exclude/>
    public void RemoveServerRpcMessageHandler(RelayMessageCode eventCode, Action<ServerEventHeader, NetDataReader> handler)
        => Remove(eventCode, handler);

    /// <exclude/>
    public void RemoveServerRpcMessageHandler(
        RelayMessageCode eventCode, Action<ServerEventHeader, DimensionId, NetDataReader> handler)
        => Remove(eventCode, handler);

    // Kept by the handler the caller passed, which is how a later remove names it
    private unsafe void Add(
        RelayMessageCode eventCode, Delegate key, Action<ServerEventHeader, DimensionId, NetDataReader> handler)
    {
        ThrowIfDisposed();

        if (!_pinnedDelegates.TryGetValue(key, out var realHandler))
        {
            realHandler = (header, dimension, data, size) =>
            {
                // convert to NetDataReader
                var reader = new NetDataReader(new Span<byte>(data, size).ToArray());

                // RPC handler writes are authoritative: auto-mark so overrides reach the owner.
                using var _ = ComponentWriteContext.EnterServerAuthoring(_netTime.GetCurrentTime(), _changeTracking);

                handler(header, dimension, reader);
            };
            _pinnedDelegates.Add(key, realHandler);
            _pinnedDelegateStore.PinDelegate(realHandler);
        }

        _toCode.TryAdd(key, []);
        _toCode[key].Add(eventCode);

        _addServerRpcMessageHandler(eventCode, realHandler);
    }

    private void Remove(RelayMessageCode eventCode, Delegate key)
    {
        ThrowIfDisposed();

        // The handler stays pinned while another code still has it
        if (!_pinnedDelegates.TryGetValue(key, out var realHandler)
            || !_toCode.TryGetValue(key, out var codes)
            || !codes.Remove(eventCode))
        {
            throw new InvalidOperationException(
                "Handler not found. Make sure to only remove handlers that were added.");
        }

        _removeServerRpcMessageHandler(eventCode, realHandler);

        if (codes.Count == 0)
        {
            _pinnedDelegateStore.UnpinDelegate(realHandler);
            _pinnedDelegates.Remove(key);
            _toCode.Remove(key);
        }
    }

    /// <summary>
    /// Sends a message to a specific player with the given data and delivery method.
    /// </summary>
    /// <param name="player"></param>
    /// <param name="data"></param>
    /// <param name="deliveryMethod"></param>
    public unsafe void SendToOne(PlayerId player, NetDataWriter data, DeliveryMethod deliveryMethod)
    {
        ThrowIfDisposed();

        fixed (byte* ptr = data.Data)
        {
            _sendToOne(player, ptr, data.Length, deliveryMethod);
        }
    }
}
