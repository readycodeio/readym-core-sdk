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
/// </summary>
/// <exclude />
[EditorBrowsable(EditorBrowsableState.Never)]
public class RpcApi : IDisposable
{
    internal struct NativeBinding
    {
        public required IntPtr AddServerRpcMessageHandler;      // AddServerRpcMessageHandlerDelegate
        public required IntPtr RemoveServerRpcMessageHandler;   // RemoveServerRpcMessageHandlerDelegate
        public required IntPtr SendToOne;                       // SendToOneDelegate
        public required IntPtr NameMessageCode;                 // NameMessageCodeDelegate
    }

    private AddServerRpcMessageHandlerDelegate? _addServerRpcMessageHandler;
    private RemoveServerRpcMessageHandlerDelegate? _removeServerRpcMessageHandler;
    private SendToOneDelegate? _sendToOne;
    private NameMessageCodeDelegate? _nameMessageCode;

    private readonly INetworkTime _netTime;
    private readonly IChangeTrackingStore _changeTracking;
    private readonly ILogger _logger;
    private readonly Dictionary<Delegate, ServerRpcHandlerDelegate> _pinnedDelegates = new();
    private readonly PinnedDelegateStore _pinnedDelegateStore;
    // A code once per time it was added, as the relay holds it
    private readonly Dictionary<Delegate, List<RelayMessageCode>> _toCode = new();

    // Set by Dispose; from then on removing a handler does nothing, and every other member that reaches the relay or the
    // pins throws
    private bool _disposed;

    internal RpcApi(INetworkTime netTime, IChangeTrackingStore changeTracking, ILogger logger)
    {
        _pinnedDelegateStore = new PinnedDelegateStore(logger);
        _netTime = netTime;
        _changeTracking = changeTracking;
        _logger = logger;
    }

    internal void Bind(NativeBinding binding)
    {
        _addServerRpcMessageHandler = Marshal.GetDelegateForFunctionPointer<AddServerRpcMessageHandlerDelegate>(binding.AddServerRpcMessageHandler);
        _removeServerRpcMessageHandler = Marshal.GetDelegateForFunctionPointer<RemoveServerRpcMessageHandlerDelegate>(binding.RemoveServerRpcMessageHandler);
        _sendToOne = Marshal.GetDelegateForFunctionPointer<SendToOneDelegate>(binding.SendToOne);
        _nameMessageCode = Marshal.GetDelegateForFunctionPointer<NameMessageCodeDelegate>(binding.NameMessageCode);
    }

    /// <summary>
    /// Unpins the handlers still added. Its owner disposes it after the relay loop's last tick, so none of them is called
    /// again.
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
        Bound(_nameMessageCode)(code, new NativeString256(name, false));
    }

    private void ThrowIfDisposed()
        => ObjectDisposedException.ThrowIf(_disposed, this);

    private static T Bound<T>(T? member) where T : Delegate
        => member ?? throw new InvalidOperationException("RpcApi is bound in BindRpcApi, and was called before it.");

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
        var add = Bound(_addServerRpcMessageHandler);

        if (!_pinnedDelegates.TryGetValue(key, out var realHandler))
        {
            realHandler = (header, dimension, data, size) =>
            {
                // convert to NetDataReader
                var reader = new NetDataReader(new Span<byte>(data, size).ToArray());

                // RPC handler writes are authoritative: auto-mark so overrides reach the owner.
                using var _ = ComponentWriteContext.EnterServerAuthoring(_netTime.GetCurrentTime(), _changeTracking);

                // NOTE: ATTENTION!!! RPC server-side handlers have been moved to the ECS thread.
                // The current implementation does the scheduling in a architecturally questionable place inside
                // `ModHostInitializer` assignment to `ptrToAddServerRpcMessageHandler`. There's probably a better
                // place to put this.
                // Being on the wrong thread means that any [ThreadStatic] state such as `ComponentWriteContext.Current`
                // would have to be carried into the ECS thread inside the scheduling capability

                // An exception must not leave this delegate, it cannot cross the interop boundary
                try
                {
                    handler(header, dimension, reader);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error in an RPC handler of code {Code} from {Sender}", header.EventCode, header.Sender);
                }
            };
            _pinnedDelegates.Add(key, realHandler);
            _pinnedDelegateStore.PinDelegate(realHandler);
        }

        _toCode.TryAdd(key, []);
        _toCode[key].Add(eventCode);

        add(eventCode, realHandler);
    }

    private void Remove(RelayMessageCode eventCode, Delegate key)
    {
        // Dispose has let go of every handler
        if (_disposed)
            return;

        var remove = Bound(_removeServerRpcMessageHandler);

        // The handler stays pinned while another code still has it
        if (!_pinnedDelegates.TryGetValue(key, out var realHandler)
            || !_toCode.TryGetValue(key, out var codes)
            || !codes.Remove(eventCode))
        {
            throw new InvalidOperationException(
                "Handler not found. Make sure to only remove handlers that were added.");
        }

        remove(eventCode, realHandler);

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
            Bound(_sendToOne)(player, ptr, data.Length, deliveryMethod);
        }
    }
}
