using System.Runtime.InteropServices;
using Friflo.Engine.ECS;
using LiteNetLib;
using Microsoft.Extensions.Logging;
using ReadyM.Api.Idents;
using ReadyM.Api.Interop;
using ReadyM.Api.Multiplayer;
using ReadyM.Api.Multiplayer.ConflictResolution;
using ReadyM.Api.Multiplayer.Interop;
using ReadyM.Relay.Server.Sdk.Interop;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Archetypes.Core;
using ReadyM.SDK.Entities;

namespace ReadyM.SDK.Server.Events;

/// <summary>Hands the host's server events to mods, with the entity each one is about as its shape.</summary>
internal sealed class ModServerEvents : IServerEvents, IDisposable
{
    public event Action<Player, Guid>? OnPlayerConnected;
    public event Action<Player, Guid, DisconnectReason>? OnPlayerDisconnected;
    public event Action<Area>? OnAreaCreated;
    public event Action<Area>? OnAreaDeleted;
    public event Action<PlayerId, FullAreaId>? OnPlayerJoinedArea;
    public event Action<PlayerId, FullAreaId>? OnPlayerLeftArea;
    public event Action<Cell>? OnCellCreated;
    public event Action<Cell>? OnCellDeleted;
    public event Action<PlayerId, FullCellId>? OnPlayerActivatedCell;
    public event Action<PlayerId, FullCellId>? OnPlayerDeactivatedCell;
    public event Action<World>? OnWorldCreated;
    public event Action<PlayerId, DimensionId, DimensionId>? OnPlayerDimensionChanged;
    public event Action<EntityHandle, DimensionId, DimensionId>? OnEntityDimensionChanged;

    public struct NativeBinding
    {
        public required IntPtr Subscribe;     // SubscribeServerEventsDelegate
        public required IntPtr Unsubscribe;   // UnsubscribeServerEventsDelegate
    }

    private readonly ServerEventHandlerDelegate _dispatch;
    private readonly PinnedDelegateStore _pinnedDelegates;
    private readonly IEntityApi _entities;
    private readonly ServerEventScopes _scopes;
    private readonly INetworkTime _netTime;
    private readonly IChangeTrackingStore _changeTracking;
    private readonly ILogger _logger;
    private UnsubscribeServerEventsDelegate? _unsubscribe;
    private bool _disposed;

    public ModServerEvents(
        IEntityApi entities,
        ServerEventScopes scopes,
        INetworkTime netTime,
        IChangeTrackingStore changeTracking,
        ILogger logger)
    {
        _entities = entities;
        _scopes = scopes;
        _netTime = netTime;
        _changeTracking = changeTracking;
        _logger = logger;
        _pinnedDelegates = new PinnedDelegateStore(logger);
        _dispatch = Dispatch;
    }

    public void Bind(NativeBinding binding)
    {
        if (_unsubscribe is not null)
            throw new InvalidOperationException("ModServerEvents is bound once, in BindModServerEvents.");

        var subscribe = Marshal.GetDelegateForFunctionPointer<SubscribeServerEventsDelegate>(binding.Subscribe);
        _unsubscribe = Marshal.GetDelegateForFunctionPointer<UnsubscribeServerEventsDelegate>(binding.Unsubscribe);

        _pinnedDelegates.PinDelegate(_dispatch);
        subscribe(_dispatch);
    }

    public void Dispose()
    {
        // Registered as both this class and IServerEvents, so the container may dispose it twice
        if (_disposed)
            return;

        _disposed = true;
        _unsubscribe?.Invoke(_dispatch);
        _pinnedDelegates.Dispose();
    }

    private void Dispatch(ServerEventKind kind, ServerEventPayload payload)
    {
        try
        {
            // The host raises these on the ECS thread
            using var _ = ComponentWriteContext.EnterServerAuthoring(_netTime.GetCurrentTime(), _changeTracking);
            Raise(kind, payload);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "A server event handler threw while handling {Kind}", kind);
        }
    }

    private void Raise(ServerEventKind kind, ServerEventPayload payload)
    {
        var dimension = payload.Dimension;

        switch (kind)
        {
            case ServerEventKind.PlayerConnected:
                _scopes.PlayerConnected(payload.Player);
                OnPlayerConnected?.Invoke(Shape<Player>(payload.Entity), payload.ReadyMId);
                break;
            case ServerEventKind.PlayerDisconnected:
                _scopes.PlayerDisconnected(payload.Player);
                OnPlayerDisconnected?.Invoke(Shape<Player>(payload.Entity), payload.ReadyMId, payload.Reason);
                break;
            case ServerEventKind.AreaCreated:
                OnAreaCreated?.Invoke(Shape<Area>(payload.Entity));
                break;
            case ServerEventKind.AreaDeleted:
                OnAreaDeleted?.Invoke(Shape<Area>(payload.Entity));
                break;
            case ServerEventKind.PlayerJoinedArea:
                OnPlayerJoinedArea?.Invoke(payload.Player, new FullAreaId(dimension, payload.Area));
                break;
            case ServerEventKind.PlayerLeftArea:
                OnPlayerLeftArea?.Invoke(payload.Player, new FullAreaId(dimension, payload.Area));
                break;
            case ServerEventKind.CellCreated:
                OnCellCreated?.Invoke(Shape<Cell>(payload.Entity));
                break;
            case ServerEventKind.CellDeleted:
                OnCellDeleted?.Invoke(Shape<Cell>(payload.Entity));
                break;
            case ServerEventKind.PlayerActivatedCell:
                OnPlayerActivatedCell?.Invoke(payload.Player, new FullCellId(dimension, payload.Area, payload.Cell));
                break;
            case ServerEventKind.PlayerDeactivatedCell:
                OnPlayerDeactivatedCell?.Invoke(payload.Player, new FullCellId(dimension, payload.Area, payload.Cell));
                break;
            case ServerEventKind.WorldEntityCreated:
                OnWorldCreated?.Invoke(Shape<World>(payload.Entity));
                break;
            case ServerEventKind.PlayerDimensionChanged:
                OnPlayerDimensionChanged?.Invoke(payload.Player, payload.PreviousDimension, dimension);
                break;
            case ServerEventKind.EntityDimensionChanged:
                OnEntityDimensionChanged?.Invoke(new EntityHandle(payload.Entity, _entities), payload.PreviousDimension, dimension);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unhandled server event kind");
        }
    }

    private T Shape<T>(RawEntity entity) where T : struct, IArchetypeQueryable
        => new() { Handle = new EntityHandle(entity, _entities) };
}
