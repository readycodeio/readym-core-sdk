using System;
using System.Collections.Generic;
using Friflo.Engine.ECS;
using Microsoft.Extensions.Logging;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.Accounting;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.ECS.Managers;
using ReadyM.Api.Multiplayer.ECS.Values;

namespace ReadyM.SDK.Client.Relay.Accounting;

/// <summary>
/// The ledger on the client. It tracks the entities the local player created or deleted and still has to send to the
/// server, and which scopes the server has told the local player it sees. ECS thread only.
/// </summary>
internal sealed class ClientLedger(EntityStore entities, NetworkedEntityManager netEntity, PlayerId localPlayer, ILogger logger)
    : EntityLedgerBase(entities, netEntity, logger)
{
    // The scopes the server has told the local player it sees, with their net ids. A null entity is the global scope.
    private readonly Dictionary<Entity, NetworkId> _seen = [];

    private readonly List<NetworkId> _deletes = [];
    private bool _deletesSent;

    // Scopes whose new entities were already sent to the server in this round.
    private readonly HashSet<Entity> _createsSent = [];
    private readonly List<Entity> _createScopes = [];

    // Greater than zero while a server message is being applied. Deletes made then are not sent back to the server.
    private int _applying;

    // Area and cell change requests the server has not confirmed yet, oldest first. An area change is stored as null, a
    // cell change as the list of cells it leaves.
    private readonly Queue<List<Entity>?> _unconfirmed = new();
    private int _areaChanges;
    private List<Entity>? _cellChange;

    /// <summary>The player this ledger belongs to. Set once the connection has been given its player id.</summary>
    public PlayerId LocalPlayer
    {
        get => localPlayer;
        set => localPlayer = value;
    }

    /// <summary>
    /// Called when the connection ended. Deletes every networked entity without sending anything, and forgets every
    /// scope.
    /// </summary>
    public void Reset()
    {
        Changing();
        _applying++;
        try
        {
            NetEntity.DeleteAllNetworkedEntities(true);
        }
        finally
        {
            _applying--;
        }

        _seen.Clear();
        _deletes.Clear();
        _unconfirmed.Clear();
        _areaChanges = 0;
        _cellChange = null;
    }

    public override bool Sees(PlayerId player, Entity scope)
        => player == localPlayer && _seen.ContainsKey(scope);

    /// <summary>Whether the local player sees the scope.</summary>
    public bool Sees(Entity scope)
        => Sees(localPlayer, scope);

    /// <summary>
    /// True if the local player may create or delete entities in the scope. All of these must hold. The player sees the
    /// scope. Outside the global scope, no area change is unconfirmed: until the server answers, the player may be
    /// leaving the scope, or may have left and rejoined it. The scope is not a cell that an unconfirmed cell change
    /// leaves. The scope is not another player's player scope, which is read-only.
    /// </summary>
    public bool MayChange(Entity scope)
        => Sees(scope) && !MayBeLeaving(scope)
           && (scope == default || !scope.HasComponent<PlayerScopeComponent>() || scope.GetComponent<MetadataComponent>().Owner == localPlayer);

    /// <summary>
    /// True if the local player may delete the entity: it owns it, the entity is client-deletable, and
    /// <see cref="MayChange"/> allows its scope.
    /// </summary>
    public bool MayDelete(Entity entity)
        => entity.GetComponent<MetadataComponent>().Owner == localPlayer && ClientDeletable.Is(entity) && MayChange(ScopeOf(entity));

    // True if an unconfirmed area or cell change might take the local player out of the scope.
    private bool MayBeLeaving(Entity scope)
        => scope != default && (_areaChanges > 0 || (_cellChange is not null && _cellChange.Contains(scope)));

    /// <summary>
    /// True if the local player may ask the server to change its cells. It must see an area, have no unconfirmed area
    /// change, and have no unconfirmed cell change.
    /// </summary>
    public bool MayChangeCells
    {
        get
        {
            if (_areaChanges > 0 || _cellChange is not null)
                return false;

            foreach (var scope in _seen.Keys)
            {
                if (scope != default && scope.HasComponent<AreaScopeComponent>())
                    return true;
            }

            return false;
        }
    }

    /// <summary>
    /// Records that the local player asked the server to join or leave an area. Allowed while a cell change is
    /// unconfirmed.
    /// </summary>
    public void AreaChangeRequested()
    {
        _areaChanges++;
        _unconfirmed.Enqueue(null);
    }

    /// <summary>
    /// Records that the local player asked the server to change its cells and will leave the given ones. Throws unless
    /// <see cref="MayChangeCells"/>.
    /// </summary>
    public void CellChangeRequested(IEnumerable<Entity> cellsLeft)
    {
        if (!MayChangeCells)
            throw new InvalidOperationException("The local player may change its cells only once properly in an area, one change at a time");

        _cellChange = [..cellsLeft];
        _unconfirmed.Enqueue(_cellChange);
    }

    /// <summary>
    /// Records that the local player asked the server for this set of active cells. Every other cell it sees is treated
    /// as being left.
    /// </summary>
    public void ActiveCellsRequested(CellId[] cells)
    {
        var left = new List<Entity>();
        foreach (var scope in _seen.Keys)
        {
            if (scope != default && scope.TryGetComponent<CellScopeComponent>(out var cell) && Array.IndexOf(cells, cell.FullCellId.CellId) < 0)
                left.Add(scope);
        }

        CellChangeRequested(left);
    }

    /// <summary>
    /// Records that the server confirmed the oldest unconfirmed area change. Cell changes requested before it that are
    /// still unconfirmed are dropped: the server ignored them, because the player was in no area at that point.
    /// </summary>
    public void AreaChangeConfirmed()
    {
        while (_unconfirmed.Count > 0 && _unconfirmed.Peek() is not null)
            _unconfirmed.Dequeue();

        if (_unconfirmed.Count == 0)
            throw new InvalidOperationException("The server confirmed a change of area nobody asked for");

        Changing();
        _unconfirmed.Dequeue();
        _areaChanges--;
        _cellChange = null;
    }

    /// <summary>
    /// Records that the server confirmed the pending cell change. The server sends the same message, unrequested, when
    /// it clears the cells of a player that leaves its area. That case is ignored.
    /// </summary>
    public void CellChangeConfirmed()
    {
        if (_unconfirmed.Count == 0 || _unconfirmed.Peek() is null)
            return;

        Changing();
        _unconfirmed.Dequeue();
        _cellChange = null;
    }

    /// <summary>
    /// Creates an entity owned by the local player in a scope where <see cref="MayChange"/> allows it, and marks it to
    /// be sent to the server.
    /// </summary>
    public Entity Create(ArchetypeId archetype, Entity scope)
    {
        if (!MayChange(scope))
            throw new InvalidOperationException($"The local player cannot create in {scope} now: see MayChange");

        Changing();
        var (entity, _) = NetEntity.CreateNetworkedEntity(archetype, scope == default ? null : scope);
        MarkUnsent(entity, PlayerId.Server);
        return entity;
    }

    /// <summary>
    /// Deletes an entity that <see cref="MayDelete"/> allows, and records the delete to be sent to the server.
    /// </summary>
    public void Delete(Entity entity)
    {
        if (!MayDelete(entity))
            throw new InvalidOperationException($"The local player cannot delete {entity.GetComponent<MetadataComponent>().NetId}: only its own client-deletable entities, where MayChange allows");

        Changing();
        entity.DeleteEntity();
    }

    /// <summary>
    /// Applies the server's message that the local player now sees a scope. The message carries the scope's own entity,
    /// except for the global scope, followed by the entities in the scope. Returns the scope entity, or a null entity
    /// for the global scope.
    /// </summary>
    public Entity ApplyEnterScope(NetworkId scope, MetadataComponent? scopeEntity)
    {
        Changing();
        _applying++;
        try
        {
            if (scope == default)
            {
                _seen[default] = default;
                return default;
            }

            Entity entity;
            if (NetEntity.TryGetEntityByNetworkId(scope, out var held))
            {
                entity = held.Value;
                if (scopeEntity is { } meta)
                    entity.GetComponent<MetadataComponent>().Owner = meta.Owner;
            }
            else
            {
                if (scopeEntity is not { } meta)
                    throw new InvalidOperationException($"The server let the local player into scope {scope} without its entity");
                entity = NetEntity.CreateRemoteNetworkedEntity(meta, null);
            }

            _seen[entity] = scope;
            return entity;
        }
        finally
        {
            _applying--;
        }
    }

    /// <summary>
    /// Applies the server's message that the local player no longer sees a scope. The scope's entities are deleted
    /// locally and nothing is sent back.
    /// </summary>
    public void ApplyLeaveScope(NetworkId scopeNetId)
    {
        Changing();
        _applying++;
        try
        {
            if (!NetEntity.TryGetEntityByNetworkId(scopeNetId, out var held))
            {
                Forget(scopeNetId);
                return;
            }

            var scope = held.Value;
            _seen.Remove(scope);
            DeleteContents(scope);
            if (scope.Tags.Has<ScopeEntityTag>())
                scope.DeleteEntity();
        }
        finally
        {
            _applying--;
        }
    }

    /// <summary>
    /// Applies an entity sent by the server. If the client already has it, only its scope and owner are updated.
    /// </summary>
    public Entity ApplyCreate(NetworkId scopeNetId, MetadataComponent meta)
    {
        Changing();
        _applying++;
        try
        {
            var scope = ScopeByNetId(scopeNetId);
            if (NetEntity.TryGetEntityByNetworkId(meta.NetId, out var held))
            {
                var entity = held.Value;
                entity.GetComponent<MetadataComponent>().Owner = meta.Owner;
                PutInScope(entity, scope);
                return entity;
            }

            return NetEntity.CreateRemoteNetworkedEntity(meta, scope == default ? null : scope);
        }
        finally
        {
            _applying--;
        }
    }

    /// <summary>
    /// Applies a delete sent by the server. Does nothing if the client already deleted the entity itself. Deleting a
    /// player entity also removes that player's scope and everything in it.
    /// </summary>
    public void ApplyDelete(NetworkId netId)
    {
        Changing();
        _applying++;
        try
        {
            if (!NetEntity.TryGetEntityByNetworkId(netId, out var held))
                return;

            var entity = held.Value;
            if (_seen.Remove(entity))
                DeleteContents(entity);
            entity.DeleteEntity();
        }
        finally
        {
            _applying--;
        }
    }

    public void ApplyOwnerChange(NetworkId netId, PlayerId owner)
    {
        Changing();
        if (NetEntity.TryGetEntityByNetworkId(netId, out var held))
            held.Value.GetComponent<MetadataComponent>().Owner = owner;
    }

    /// <summary>
    /// Applies a scope change sent by the server. What happens depends on what the client has at that moment. If it has
    /// the entity and sees the new scope, the entity is moved. If it only sees the new scope, the entity is created. If
    /// it only has the entity, the entity is deleted. Otherwise nothing happens.
    /// </summary>
    public void ApplyScopeChange(NetworkId scopeNetId, MetadataComponent meta)
    {
        Changing();
        _applying++;
        try
        {
            var held = NetEntity.TryGetEntityByNetworkId(meta.NetId, out var found);
            var sees = TryGetScope(scopeNetId, out var scope) && _seen.ContainsKey(scope);
            if (held && sees)
            {
                found!.Value.GetComponent<MetadataComponent>().Owner = meta.Owner;
                PutInScope(found.Value, scope);
            }
            else if (sees)
            {
                NetEntity.CreateRemoteNetworkedEntity(meta, scope == default ? null : scope);
            }
            else if (held)
            {
                found!.Value.DeleteEntity();
            }
        }
        finally
        {
            _applying--;
        }
    }

    /// <summary>
    /// Adds one create entry for each scope that has unsent entities, and one delete entry for all recorded deletes.
    /// </summary>
    protected override void Collect()
    {
        _createScopes.Clear();
        foreach (var scope in MarkedGroups().Keys.Select(selection => selection.Scope))
        {
            // Two kinds of scope are skipped. A scope the server has not told the player it sees gets no creates sent
            // for it. A scope the player may be leaving keeps its creates until the server confirms the change.
            if (_seen.ContainsKey(scope) && !MayBeLeaving(scope) && !_createsSent.Contains(scope) && !_createScopes.Contains(scope))
                _createScopes.Add(scope);
        }

        foreach (var scope in _createScopes)
        {
            _seen.TryGetValue(scope, out var scopeNetId);
            Owe(LedgerEntryKind.Create, (scope, scope, true, PlayerId.Server, default), scopeNetId, PlayerId.Server, [PlayerId.Server], null);
        }

        if (_deletes.Count > 0 && !_deletesSent)
            Owe(LedgerEntryKind.Delete, (default, default, false, PlayerId.Server, default), default, PlayerId.Server, [PlayerId.Server], [.._deletes]);
    }

    protected override void OnSent(in LedgerEntry entry, int source)
    {
        if (entry.Kind == LedgerEntryKind.Delete)
            _deletesSent = true;
        else
            _createsSent.Add(entry.Scope);
    }

    protected override bool IsHeldBack(Entity entity)
    {
        var scope = ScopeOf(entity);
        return _seen.ContainsKey(scope) && MayBeLeaving(scope);
    }

    protected override void OnDeleted(Entity entity)
    {
        if (_applying > 0 || entity.Tags.Has<LocallyCreatedEntityTag>())
            return;

        var meta = entity.GetComponent<MetadataComponent>();
        if (meta.Owner == localPlayer)
            _deletes.Add(meta.NetId);
    }

    protected override void OnCommit()
    {
        _deletes.Clear();
        _deletesSent = false;
        _createsSent.Clear();
    }

    private Entity ScopeByNetId(NetworkId scopeNetId)
        => TryGetScope(scopeNetId, out var scope)
            ? scope
            : throw new InvalidOperationException($"The server named scope {scopeNetId}, which the client does not hold");

    /// <summary>
    /// Finds the scope entity for a net id. The default net id gives a null entity, the global scope. Returns false if
    /// the client has no entity with that id.
    /// </summary>
    private bool TryGetScope(NetworkId scopeNetId, out Entity scope)
    {
        scope = default;
        if (scopeNetId == default)
            return true;
        if (!NetEntity.TryGetEntityByNetworkId(scopeNetId, out var found))
            return false;

        scope = found.Value;
        return true;
    }

    /// <summary>Removes a scope from the seen scopes when its entity is already gone.</summary>
    private void Forget(NetworkId scopeNetId)
    {
        foreach (var pair in _seen)
        {
            if (pair.Value == scopeNetId)
            {
                _seen.Remove(pair.Key);
                return;
            }
        }
    }
}
