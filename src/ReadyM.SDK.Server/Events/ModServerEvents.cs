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
    private readonly INetworkTime _netTime;
    private readonly IChangeTrackingStore _changeTracking;
    private readonly ILogger _logger;
    private UnsubscribeServerEventsDelegate? _unsubscribe;
    private bool _disposed;

    public ModServerEvents(
        IEntityApi entities,
        INetworkTime netTime,
        IChangeTrackingStore changeTracking,
        ILogger logger)
    {
        _entities = entities;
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
        // The host raises these on the ECS thread
        using var _ = ComponentWriteContext.EnterServerAuthoring(_netTime.GetCurrentTime(), _changeTracking);
        Raise(kind, payload);
    }

    private void Raise(ServerEventKind kind, ServerEventPayload payload)
    {
        var dimension = payload.Dimension;

        switch (kind)
        {
            case ServerEventKind.PlayerConnected:
                Raise(kind, in payload, OnPlayerConnected, Shape<Player>(payload.Entity), payload.ReadyMId);
                break;
            case ServerEventKind.PlayerDisconnected:
                Raise(kind, in payload, OnPlayerDisconnected, Shape<Player>(payload.Entity), payload.ReadyMId, payload.Reason);
                break;
            case ServerEventKind.AreaCreated:
                Raise(kind, in payload, OnAreaCreated, Shape<Area>(payload.Entity));
                break;
            case ServerEventKind.AreaDeleted:
                Raise(kind, in payload, OnAreaDeleted, Shape<Area>(payload.Entity));
                break;
            case ServerEventKind.PlayerJoinedArea:
                Raise(kind, in payload, OnPlayerJoinedArea, payload.Player, new FullAreaId(dimension, payload.Area));
                break;
            case ServerEventKind.PlayerLeftArea:
                Raise(kind, in payload, OnPlayerLeftArea, payload.Player, new FullAreaId(dimension, payload.Area));
                break;
            case ServerEventKind.CellCreated:
                Raise(kind, in payload, OnCellCreated, Shape<Cell>(payload.Entity));
                break;
            case ServerEventKind.CellDeleted:
                Raise(kind, in payload, OnCellDeleted, Shape<Cell>(payload.Entity));
                break;
            case ServerEventKind.PlayerActivatedCell:
                Raise(kind, in payload, OnPlayerActivatedCell, payload.Player, new FullCellId(dimension, payload.Area, payload.Cell));
                break;
            case ServerEventKind.PlayerDeactivatedCell:
                Raise(kind, in payload, OnPlayerDeactivatedCell, payload.Player, new FullCellId(dimension, payload.Area, payload.Cell));
                break;
            case ServerEventKind.WorldEntityCreated:
                Raise(kind, in payload, OnWorldCreated, Shape<World>(payload.Entity));
                break;
            case ServerEventKind.PlayerDimensionChanged:
                Raise(kind, in payload, OnPlayerDimensionChanged, payload.Player, payload.PreviousDimension, dimension);
                break;
            case ServerEventKind.EntityDimensionChanged:
                Raise(kind, in payload, OnEntityDimensionChanged, new EntityHandle(payload.Entity, _entities), payload.PreviousDimension, dimension);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unhandled server event kind");
        }
    }

    private void Raise<T0>(ServerEventKind kind, in ServerEventPayload payload, Action<T0>? handlers, T0 arg0)
    {
        foreach (var handler in Delegate.EnumerateInvocationList(handlers))
        {
            try
            {
                handler(arg0);
            }
            catch (Exception ex)
            {
                LogThrown(ex, kind, in payload, handler);
            }
        }
    }

    private void Raise<T0, T1>(ServerEventKind kind, in ServerEventPayload payload, Action<T0, T1>? handlers, T0 arg0, T1 arg1)
    {
        foreach (var handler in Delegate.EnumerateInvocationList(handlers))
        {
            try
            {
                handler(arg0, arg1);
            }
            catch (Exception ex)
            {
                LogThrown(ex, kind, in payload, handler);
            }
        }
    }

    private void Raise<T0, T1, T2>(ServerEventKind kind, in ServerEventPayload payload, Action<T0, T1, T2>? handlers, T0 arg0, T1 arg1, T2 arg2)
    {
        foreach (var handler in Delegate.EnumerateInvocationList(handlers))
        {
            try
            {
                handler(arg0, arg1, arg2);
            }
            catch (Exception ex)
            {
                LogThrown(ex, kind, in payload, handler);
            }
        }
    }

    private void LogThrown(Exception ex, ServerEventKind kind, in ServerEventPayload payload, Delegate handler)
        => _logger.LogError(ex,
            "Server event handler {Handler}.{Method} of mod '{Mod}' threw for {Kind} ({About}), it is skipped for this event",
            handler.Method.DeclaringType?.FullName, handler.Method.Name, handler.Method.DeclaringType?.Assembly.GetName().Name,
            kind, About(kind, in payload));

    // Names only what the host fills for the kind
    private static string About(ServerEventKind kind, in ServerEventPayload payload) => kind switch
    {
        ServerEventKind.PlayerConnected or ServerEventKind.PlayerDisconnected
            => $"{payload.Player}, entity {payload.Entity.Id}",
        ServerEventKind.AreaCreated or ServerEventKind.AreaDeleted
            => $"area {payload.Area} in {payload.Dimension}, entity {payload.Entity.Id}",
        ServerEventKind.PlayerJoinedArea or ServerEventKind.PlayerLeftArea
            => $"{payload.Player}, area {payload.Area} in {payload.Dimension}",
        ServerEventKind.CellCreated or ServerEventKind.CellDeleted
            => $"cell {payload.Cell} of area {payload.Area} in {payload.Dimension}, entity {payload.Entity.Id}",
        ServerEventKind.PlayerActivatedCell or ServerEventKind.PlayerDeactivatedCell
            => $"{payload.Player}, cell {payload.Cell} of area {payload.Area} in {payload.Dimension}",
        ServerEventKind.PlayerDimensionChanged
            => $"{payload.Player}, {payload.PreviousDimension} to {payload.Dimension}",
        ServerEventKind.EntityDimensionChanged
            => $"entity {payload.Entity.Id}, {payload.PreviousDimension} to {payload.Dimension}",
        _ => $"entity {payload.Entity.Id}",
    };

    private T Shape<T>(RawEntity entity) where T : struct, IArchetypeQueryable
        => new() { Handle = new EntityHandle(entity, _entities) };
}
