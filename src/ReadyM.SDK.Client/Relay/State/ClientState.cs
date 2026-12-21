using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Microsoft.Extensions.Logging;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Helpers;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.Client;
using ReadyM.Api.Multiplayer.Common;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.ECS.Managers;
using ReadyM.Api.Multiplayer.ECS.Values;
using ReadyM.Api.Multiplayer.Protocol;

namespace ReadyM.SDK.Client.Relay.State;

internal class ClientState : IDisposable
{
    private class ReconcileSystem(ClientState owner) : BaseSystem
    {
        protected internal override void OnUpdateGroup()
        {
            owner.ReconcileAreaPlayers(OtherPlayerInsideAreaReason.OtherJoined);
            owner.CapturePendingActiveCells();
        }
    }

    public struct DimensionEntry
    {
        public DimensionId Dimension { get; internal set; }
        public Entity DimensionEntity { get; internal set; }
        public NetworkId DimensionNetworkId { get; internal set; }
    }

    public struct AreaEntry
    {
        public FullAreaId AreaId { get; internal set; }
        public Entity AreaEntity { get; internal set; }
        public NetworkId AreaNetworkId { get; internal set; }

        public List<PlayerId> AreaPlayers { get; internal set; }
    }

    public struct CellEntry
    {
        public CellId CellId { get; internal set; }
        public Entity CellEntity { get; internal set; }
        public NetworkId CellNetworkId { get; internal set; }

        /// <summary>Players for whom this cell is considered active.</summary>
        public List<PlayerId> CellPlayers { get; internal set; }
    }

    public struct PlayerEntry
    {
        public PlayerId PlayerId { get; internal set; }
        public Entity PlayerEntity { get; internal set; }
        public NetworkId PlayerNetworkId { get; internal set; }
        public FullAreaId? CurrentAreaId { get; internal set; }
    }

    private readonly ArchetypeRegistry _archetypes;
    private readonly EntityStore _world;
    private readonly INetworkedEntityManager _netEntity;
    private readonly IRelayClient _relayClient;
    private readonly ILogger _logger;

    private readonly List<PlayerId> _allPlayers = [];
    private readonly Dictionary<PlayerId, PlayerEntry> _playerEntries = new();

    // NOTE: For performance. The same as _pendingPlayerEntries[_localPlayerId]
    private PlayerEntry? _localPlayerEntry;

    private DimensionEntry? _currentDimensionEntry;

    private AreaEntry? _currentAreaEntry;

    // Game thread only: captured once per frame.
    private CellId[]? _pendingActiveCells;

    private readonly List<CellEntry> _currentCellEntries = new();

    private readonly object _lock = new();

    // The players the server says are in the local player's area: written on the net thread, read on the ECS thread,
    // both under the lock. PRODUCER: RelayClient's area events. CONSUMER: ReconcileAreaPlayers. ATOMICITY: the set and
    // its changed flag together.
    private readonly HashSet<PlayerId> _netAreaPlayers = [];
    private bool _netAreaPlayersChanged;

    // The active cells the server last confirmed, null outside an area. Written on the net thread, read on the ECS
    // thread, both under the lock.
    private CellId[]? _netActiveCells;

    private readonly ReconcileSystem _system;

    public bool IsConnected
        => _localPlayerEntry != null;

    public PlayerId? LocalPlayerId
        => _localPlayerEntry?.PlayerId;

    public PlayerEntry? LocalPlayerEntry
        => _localPlayerEntry;

    public Entity? LocalPlayerEntity
        => _localPlayerEntry?.PlayerEntity;

    internal ArchetypeRegistry Archetypes => _archetypes;

    internal EntityStore World => _world;

    public BaseSystem System
        => _system;

    public Api.Helpers.ReadOnlyList<PlayerId> AllPlayers => new(_allPlayers);
    public Api.Helpers.ReadOnlyList<PlayerId> OtherPlayers => new(Without(_allPlayers, LocalPlayerId));
    public System.Collections.ObjectModel.ReadOnlyDictionary<PlayerId, PlayerEntry> PlayerEntries => new(_playerEntries);
    public Api.Helpers.ReadOnlyList<PlayerId> AreaPlayers => (_currentAreaEntry?.AreaPlayers).NullableWrapReadOnly();
    public Api.Helpers.ReadOnlyList<PlayerId> OtherAreaPlayers => (_currentAreaEntry is { } area ? Without(area.AreaPlayers, LocalPlayerId) : null).NullableWrapReadOnly();

    public bool JoinedArea
        => _currentAreaEntry is { } value && value.AreaId.Area != AreaId.Invalid;

    public FullAreaId? CurrentAreaId
        => _currentAreaEntry?.AreaId;

    public DimensionId? CurrentDimension
        => _currentDimensionEntry?.Dimension;

    public Entity? CurrentDimensionEntity
        => _currentDimensionEntry?.DimensionEntity;

    public Api.Helpers.ReadOnlyList<CellId> ActiveCells
        => _currentCellEntries.Select(entry => entry.CellId).ToList().WrapReadOnly();

    /// <summary>The active cells the local player is changing to and that are not applied yet, or null when none are.</summary>
    public Api.Helpers.ReadOnlyList<CellId>? PendingActiveCells
        => _pendingActiveCells?.ToList().WrapReadOnly();

    public Api.Helpers.ReadOnlyList<CellEntry> ActiveCellEntries
        => _currentCellEntries.WrapReadOnly();

    public CellEntry? GetActiveCellEntry(CellId cellId)
        => IndexOfCell(cellId) is var index and >= 0 ? _currentCellEntries[index] : default(CellEntry).CellId == cellId ? default(CellEntry) : null;

    private bool IsLocalCellMaster(Entity cellEntity)
        => cellEntity != default
           && cellEntity.HasComponent<CellScopeComponent>()
           && LocalPlayerId is { } local
           && cellEntity.GetComponent<CellScopeComponent>().MasterClient == local;

    public AreaEntry? CurrentAreaEntry
        => _currentAreaEntry;

    public Entity? CurrentAreaEntity
        => _currentAreaEntry?.AreaEntity;

    public event Action<PlayerId, Entity>? OnConnected;
    public event Action<PlayerId, Entity?, DisconnectedReason>? OnDisconnected;
    public event Action<PlayerId, Entity, OtherPlayerCreatedReason>? OnOtherPlayerCreated;
    public event Action<PlayerId, Entity, OtherPlayerDeletedReason>? OnOtherPlayerDeleted;

    public event Action<FullAreaId, Entity>? OnJoinedArea;
    public event Action<FullAreaId, Entity>? OnLeftArea;

    /// <summary>Fired once the joined dimension's scope entity has arrived: the dimension and that entity.</summary>
    public event Action<DimensionId, Entity>? OnJoinedDimension;

    /// <summary>Fired before the dimension's scope entity and what it holds are deleted.</summary>
    public event Action<DimensionId, Entity>? OnLeftDimension;
    /// <summary>
    /// Fired when a cell is activated for a player.
    /// FullCellId along with the Entity represents the cell, boolean indicates if the local player is the master of that cell.
    /// </summary>
    public event Action<FullCellId, Entity, bool>? OnActivatedCell;
    /// <summary>
    /// Fired when a cell is deactivated for a player.
    /// FullCellId along with the Entity represents the cell, boolean indicates if the local player was the master of that cell.
    /// </summary>
    public event Action<FullCellId, Entity, bool>? OnDeactivatedCell;
    public event Action<PlayerId, FullAreaId, OtherPlayerInsideAreaReason>? OnOtherPlayerInsideArea;
    public event Action<PlayerId, FullAreaId, OtherPlayerOutsideAreaReason>? OnOtherPlayerOutsideArea;

    public ClientState(
        ArchetypeRegistry archetypes,
        EntityStore world,
        INetworkedEntityManager netEntity,
        IRelayClient relayClient,
        ILogger logger)
    {
        _archetypes = archetypes;
        _world = world;
        _netEntity = netEntity;
        _relayClient = relayClient;
        _logger = logger;

        _system = new ReconcileSystem(this);

        _relayClient.OnConnected += OnConnectedHandler;
        _relayClient.OnJoinedArea += OnJoinedAreaHandler;
        _relayClient.OnLeftArea += OnLeftAreaHandler;
        _relayClient.OnActiveCellsSet += OnActiveCellsSetHandler;
        _relayClient.OnOtherPlayerDisconnected += OnOtherPlayerDisconnectedHandler;
        _relayClient.OnOtherPlayerJoinedArea += OnOtherPlayerJoinedAreaHandler;
        _relayClient.OnOtherPlayerLeftArea += OnOtherPlayerLeftAreaHandler;
    }

    public void Dispose()
    {
        _relayClient.OnOtherPlayerLeftArea -= OnOtherPlayerLeftAreaHandler;
        _relayClient.OnOtherPlayerJoinedArea -= OnOtherPlayerJoinedAreaHandler;
        _relayClient.OnOtherPlayerDisconnected -= OnOtherPlayerDisconnectedHandler;
        _relayClient.OnActiveCellsSet -= OnActiveCellsSetHandler;
        _relayClient.OnLeftArea -= OnLeftAreaHandler;
        _relayClient.OnJoinedArea -= OnJoinedAreaHandler;
        _relayClient.OnConnected -= OnConnectedHandler;
    }

    private void OnConnectedHandler(IRelayClientNetworkThreadContext context, PlayerId playerId, uint nextId)
        => _netEntity.SetNextNetworkedId(nextId);

    private void OnJoinedAreaHandler(IRelayClientNetworkThreadContext context, FullAreaId areaId)
    {
        lock (_lock)
        {
            _netActiveCells = null;
            _netAreaPlayers.Clear();
            foreach (var player in context.AreaPlayers)
                _netAreaPlayers.Add(player);
            _netAreaPlayersChanged = true;
        }
    }

    private void OnLeftAreaHandler(IRelayClientNetworkThreadContext context)
    {
        lock (_lock)
        {
            _netActiveCells = null;
            _netAreaPlayers.Clear();
            _netAreaPlayersChanged = true;
        }
    }

    private void OnActiveCellsSetHandler(IRelayClientNetworkThreadContext context)
    {
        lock (_lock)
        {
            _netActiveCells = [.. context.ActiveCells];
        }
    }

    // Uses the requested cells if a request is open. Otherwise uses the confirmed cells, but only while one of their
    // cell scopes has not arrived yet.
    private void CapturePendingActiveCells()
    {
        // Read before the confirmed set, because RelayClient stores the server's answer before it clears the request.
        var requested = _relayClient.RequestedActiveCells;
        CellId[]? confirmed;
        lock (_lock)
        {
            confirmed = _netActiveCells;
        }

        if (requested is { } cells)
            _pendingActiveCells = [.. cells];
        else if (confirmed != null && (confirmed.Length != _currentCellEntries.Count || !HasEveryCell(confirmed)))
            _pendingActiveCells = confirmed;
        else
            _pendingActiveCells = null;
    }

    private void OnOtherPlayerJoinedAreaHandler(IRelayClientNetworkThreadContext context, PlayerId playerId)
    {
        lock (_lock)
        {
            _netAreaPlayers.Add(playerId);
            _netAreaPlayersChanged = true;
        }
    }

    private void OnOtherPlayerLeftAreaHandler(IRelayClientNetworkThreadContext context, PlayerId playerId)
        => RemoveNetAreaPlayer(playerId);

    private void OnOtherPlayerDisconnectedHandler(IRelayClientNetworkThreadContext context, PlayerId playerId)
        => RemoveNetAreaPlayer(playerId);

    private void RemoveNetAreaPlayer(PlayerId playerId)
    {
        lock (_lock)
        {
            _netAreaPlayers.Remove(playerId);
            _netAreaPlayersChanged = true;
        }
    }

    private bool HasEveryCell(CellId[] cells)
    {
        foreach (var id in cells)
        {
            if (IndexOfCell(id) < 0)
                return false;
        }

        return true;
    }

    private int IndexOfCell(CellId cellId)
    {
        for (var i = 0; i < _currentCellEntries.Count; i++)
        {
            if (_currentCellEntries[i].CellId == cellId)
                return i;
        }

        return -1;
    }

    private int IndexOfCell(Entity cellEntity)
    {
        for (var i = 0; i < _currentCellEntries.Count; i++)
        {
            if (_currentCellEntries[i].CellEntity == cellEntity)
                return i;
        }

        return -1;
    }

    private static List<PlayerId> Without(List<PlayerId> players, PlayerId? excluded)
    {
        var others = new List<PlayerId>();
        foreach (var player in players)
        {
            if (player != excluded)
                others.Add(player);
        }

        return others;
    }

    /// <summary>
    /// Called after a scope's snapshot was applied. The global snapshot connects the local player, an area snapshot
    /// makes it join the area, and a cell snapshot activates the cell. A null entity is the global scope. ECS thread.
    /// </summary>
    internal void ScopeEntered(Entity scope)
    {
        if (scope == default)
        {
            EnterGlobal();
        }
        else if (_localPlayerEntry is not { } local)
        {
            _logger.LogError("Scope {Scope} arrived before the local player's entity", scope.GetComponent<MetadataComponent>().NetId);
        }
        else if (scope.TryGetComponent<DimensionScopeComponent>(out var dimension))
        {
            if (_currentDimensionEntry is { } current)
            {
                if (current.DimensionEntity == scope)
                    return;

                ScopeLeaving(current.DimensionEntity);
            }

            _currentDimensionEntry = new DimensionEntry
            {
                Dimension = dimension.Id,
                DimensionEntity = scope,
                DimensionNetworkId = scope.GetComponent<MetadataComponent>().NetId,
            };
            _logger.LogInformation("ECS JOINED {Dimension}", dimension.Id);
            OnJoinedDimension?.Invoke(dimension.Id, scope);
        }
        else if (scope.TryGetComponent<AreaScopeComponent>(out var area))
        {
            if (_currentAreaEntry is { } current)
            {
                if (current.AreaEntity == scope)
                    return;

                ScopeLeaving(current.AreaEntity);
            }

            _currentAreaEntry = new AreaEntry
            {
                AreaId = area.FullAreaId,
                AreaEntity = scope,
                AreaNetworkId = scope.GetComponent<MetadataComponent>().NetId,
                AreaPlayers = [local.PlayerId],
            };
            SetAreaOf(local.PlayerId, area.FullAreaId);
            _logger.LogInformation("ECS JOINING {AreaId} by player {PlayerId}", area.FullAreaId, local.PlayerId);
            OnJoinedArea?.Invoke(area.FullAreaId, scope);
            ReconcileAreaPlayers(OtherPlayerInsideAreaReason.NotifyAfterSelfJoined, force: true);
        }
        else if (scope.TryGetComponent<CellScopeComponent>(out var cell))
        {
            if (_currentAreaEntry?.AreaId != cell.FullCellId.Area || IndexOfCell(scope) >= 0)
                return;

            _currentCellEntries.Add(new CellEntry
            {
                CellId = cell.FullCellId.CellId,
                CellEntity = scope,
                CellNetworkId = scope.GetComponent<MetadataComponent>().NetId,
                CellPlayers = [],
            });
            OnActivatedCell?.Invoke(cell.FullCellId, scope, IsLocalCellMaster(scope));
        }
    }

    private void EnterGlobal()
    {
        if (_localPlayerEntry != null || _relayClient.PlayerId is not { } playerId)
            return;

        foreach (var entity in _world.Query<PlayerScopeComponent, MetadataComponent>().Entities)
        {
            if (entity.GetComponent<PlayerScopeComponent>().PlayerId != playerId)
                continue;

            var entry = AddPlayer(playerId, entity);
            _localPlayerEntry = entry;
            OnConnected?.Invoke(playerId, entity);
            break;
        }

        if (_localPlayerEntry == null)
        {
            _logger.LogError("The global snapshot arrived without the entity of the local player {PlayerId}", playerId);
            return;
        }

        foreach (var entity in _world.Query<PlayerScopeComponent, MetadataComponent>().Entities)
            PlayerEntityArrived(entity, OtherPlayerCreatedReason.NotifyAfterSelfConnected);
    }

    /// <summary>
    /// Called when a player entity was created here. For another player's entity, this is how the client learns that
    /// the player exists. ECS thread.
    /// </summary>
    internal void PlayerEntityArrived(Entity entity, OtherPlayerCreatedReason reason = OtherPlayerCreatedReason.OtherConnected)
    {
        var playerId = entity.GetComponent<PlayerScopeComponent>().PlayerId;
        if (_localPlayerEntry == null || _playerEntries.ContainsKey(playerId))
            return;

        AddPlayer(playerId, entity);
        OnOtherPlayerCreated?.Invoke(playerId, entity, reason);
        ReconcileAreaPlayers(OtherPlayerInsideAreaReason.OtherJoined, force: true);
    }

    private PlayerEntry AddPlayer(PlayerId playerId, Entity entity)
    {
        var entry = new PlayerEntry
        {
            PlayerId = playerId,
            PlayerEntity = entity,
            PlayerNetworkId = entity.GetComponent<MetadataComponent>().NetId,
            CurrentAreaId = null,
        };
        _allPlayers.Add(playerId);
        _playerEntries.Add(playerId, entry);
        return entry;
    }

    /// <summary>
    /// Called when the local player stops seeing a scope: its area, one of its cells, or another player's entity. The
    /// scope can still be read. ECS thread.
    /// </summary>
    internal void ScopeLeaving(Entity scope)
    {
        if (_currentAreaEntry is { } area && area.AreaEntity == scope)
        {
            LeaveArea(area, OtherPlayerOutsideAreaReason.NotifyBeforeSelfLeft);
        }
        else if (_currentDimensionEntry is { } dimension && dimension.DimensionEntity == scope)
        {
            _logger.LogInformation("ECS LEFT {Dimension}", dimension.Dimension);
            OnLeftDimension?.Invoke(dimension.Dimension, scope);
            _currentDimensionEntry = null;
        }
        else if (IndexOfCell(scope) is var index and >= 0)
        {
            DeactivateCell(index);
        }
        else if (scope.TryGetComponent<PlayerScopeComponent>(out var player) && player.PlayerId != LocalPlayerId
                 && _playerEntries.TryGetValue(player.PlayerId, out var entry))
        {
            if (_currentAreaEntry is { } current && current.AreaPlayers.Remove(player.PlayerId))
                OnOtherPlayerOutsideArea?.Invoke(player.PlayerId, current.AreaId, OtherPlayerOutsideAreaReason.OtherDisconnected);

            OnOtherPlayerDeleted?.Invoke(player.PlayerId, entry.PlayerEntity, OtherPlayerDeletedReason.OtherDisconnected);
            _allPlayers.Remove(player.PlayerId);
            _playerEntries.Remove(player.PlayerId);
        }
    }

    /// <summary>
    /// Called when the connection ended. Leaves every scope and forgets every player. The caller deletes the entities
    /// afterwards. ECS thread.
    /// </summary>
    internal void Disconnected(DisconnectedReason reason)
    {
        lock (_lock)
        {
            _netAreaPlayers.Clear();
            _netAreaPlayersChanged = false;
            _netActiveCells = null;
        }

        _pendingActiveCells = null;
        if (_localPlayerEntry is not { } local)
            return;

        if (_currentAreaEntry is { } area)
            LeaveArea(area, OtherPlayerOutsideAreaReason.NotifyBeforeSelfDisconnected);

        foreach (var other in Without(_allPlayers, local.PlayerId))
            OnOtherPlayerDeleted?.Invoke(other, _playerEntries[other].PlayerEntity, OtherPlayerDeletedReason.NotifyBeforeSelfDisconnected);

        if (_currentDimensionEntry is { } dimension)
        {
            OnLeftDimension?.Invoke(dimension.Dimension, dimension.DimensionEntity);
            _currentDimensionEntry = null;
        }

        OnDisconnected?.Invoke(local.PlayerId, local.PlayerEntity, reason);
        _allPlayers.Clear();
        _playerEntries.Clear();
        _localPlayerEntry = null;
    }

    private void LeaveArea(AreaEntry area, OtherPlayerOutsideAreaReason reason)
    {
        for (var i = _currentCellEntries.Count - 1; i >= 0; i--)
            DeactivateCell(i);

        foreach (var other in Without(area.AreaPlayers, LocalPlayerId))
        {
            OnOtherPlayerOutsideArea?.Invoke(other, area.AreaId, reason);
            SetAreaOf(other, null);
        }

        _logger.LogInformation("ECS LEAVING {AreaId} by player {PlayerId}", area.AreaId, LocalPlayerId);
        OnLeftArea?.Invoke(area.AreaId, area.AreaEntity);
        _currentAreaEntry = null;
        if (LocalPlayerId is { } local)
            SetAreaOf(local, null);
    }

    private void DeactivateCell(int index)
    {
        var cell = _currentCellEntries[index];
        var wasMaster = IsLocalCellMaster(cell.CellEntity);
        _currentCellEntries.RemoveAt(index);
        OnDeactivatedCell?.Invoke(new FullCellId(_currentAreaEntry!.Value.AreaId, cell.CellId), cell.CellEntity, wasMaster);
    }

    private void SetAreaOf(PlayerId playerId, FullAreaId? areaId)
    {
        if (!_playerEntries.TryGetValue(playerId, out var entry))
            return;

        entry.CurrentAreaId = areaId;
        _playerEntries[playerId] = entry;
        if (playerId == LocalPlayerId)
            _localPlayerEntry = entry;
    }

    // Updates the area's player list to match the players the server reports, limited to players known on this client.
    private void ReconcileAreaPlayers(OtherPlayerInsideAreaReason reason, bool force = false)
    {
        if (_currentAreaEntry is not { } area)
            return;

        List<PlayerId> inArea;
        lock (_lock)
        {
            if (!force && !_netAreaPlayersChanged)
                return;

            _netAreaPlayersChanged = false;
            inArea = [.. _netAreaPlayers];
        }

        var leftArea = new List<PlayerId>();
        foreach (var player in area.AreaPlayers)
        {
            if (player != LocalPlayerId && !inArea.Contains(player))
                leftArea.Add(player);
        }

        foreach (var other in leftArea)
        {
            area.AreaPlayers.Remove(other);
            SetAreaOf(other, null);
            OnOtherPlayerOutsideArea?.Invoke(other, area.AreaId, OtherPlayerOutsideAreaReason.OtherLeft);
        }

        foreach (var other in inArea)
        {
            if (area.AreaPlayers.Contains(other) || !_playerEntries.ContainsKey(other))
                continue;

            area.AreaPlayers.Add(other);
            SetAreaOf(other, area.AreaId);
            OnOtherPlayerInsideArea?.Invoke(other, area.AreaId, reason);
        }
    }
}
