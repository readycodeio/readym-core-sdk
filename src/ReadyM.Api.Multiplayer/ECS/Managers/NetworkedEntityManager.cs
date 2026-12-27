using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Friflo.Engine.ECS;
using Microsoft.Extensions.Logging;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.ECS.Values;

namespace ReadyM.Api.Multiplayer.ECS.Managers;

internal sealed class NetworkedEntityManager : INetworkedEntityManager, IDisposable
{
    private readonly ArchetypeRegistry _archetypes;
    private readonly EntityStore _world;
    private readonly CommandBuffer _commandBuffer;
    private readonly IPlayerIdProvider _playerIdProvider;
    private readonly ILogger _logger;

    private readonly ComponentIndex<MetadataComponent, NetworkId> _ix;
    private readonly HashSet<NetworkId> _netIdTombstones = [];

    private uint _nextNetworkedId;

    // NOTE: This event will be fired on the ECS thread.
    public event Action<NetworkId, Entity>? OnEntityDelete;

    /// <summary>
    /// Raised when a networked entity is created on this machine. The entity already has
    /// <see cref="LocallyCreatedEntityTag"/>.
    /// </summary>
    public event Action<Entity>? OnEntityCreated;

    /// <summary>
    /// If set, <see cref="MoveToScope"/> calls this to move an entity instead of deleting it and creating it again.
    /// </summary>
    public Action<Entity, Entity?>? MoveOverride;

    /// <summary>
    /// If set, called before a networked entity is deleted. Returning false refuses the delete and leaves the entity
    /// unchanged.
    /// </summary>
    public Func<Entity, bool>? DeleteGuard;

    public NetworkedEntityManager(
        ArchetypeRegistry archetypes,
        EntityStore world,
        IPlayerIdProvider playerIdProvider,
        ILogger logger)
    {
        _archetypes = archetypes;
        _world = world;
        _playerIdProvider = playerIdProvider;
        _commandBuffer = world.GetCommandBuffer();
        _commandBuffer.ReuseBuffer = true;
        _logger = logger;

        _ix = _world.ComponentIndex<MetadataComponent, NetworkId>();

        // it's fine to subscribe here, since this is the only class that can create entities with MetadataComponent, so we won't miss any events
        _world.OnEntityDelete += OnEntityDeleteHandler;
    }

    public void Dispose()
    {
        _world.OnEntityDelete -= OnEntityDeleteHandler;
    }

    public void SetNextNetworkedId(uint nextId)
    {
        _nextNetworkedId = nextId;
    }

    public bool IsNetworkEntityDeleted(NetworkId netId)
    {
        return _netIdTombstones.Contains(netId);
    }

    private int _skipNetSync;

    private void OnEntityDeleteHandler(EntityDelete evt)
    {
        if (evt.Entity.TryGetComponent<MetadataComponent>(out var meta))
        {
            _netIdTombstones.Add(meta.NetId);

            if (_skipNetSync == 0)
                OnEntityDelete?.Invoke(meta.NetId, evt.Entity);
        }
    }

    public (Entity Entity, NetworkId NetId) CreateNetworkedEntity(
        ArchetypeId archetypeId,
        Entity? scopeEntity,
        Action<EntityBuilder>? setComponents = null,
        PlayerId? ownerOverride = null)
    {
        var netId = NextNetworkId();
        var owner = ownerOverride ?? netId.Creator;
        var meta = new MetadataComponent(netId, archetypeId, owner);
        var entity = _archetypes.CreateEntity(archetypeId, b =>
        {
            b.Add(meta);
            if (scopeEntity != null)
            {
                var scope = new InScopeComponent(scopeEntity.Value);
                b.Add(scope);
            }

            // NOTE: This is added "temporarily" in order to mark the entity as not yet propagated over the network
            // Once the entity is propagated, this tag gets removed.
            b.AddTag<LocallyCreatedEntityTag>();
            setComponents?.Invoke(b);
        });

        _logger.LogDebug("Network entity {Archetype} {NetId} created (locally)", meta.Archetype, meta.NetId);
        OnEntityCreated?.Invoke(entity);

        return (entity, netId);
    }

    public Entity CreateRemoteNetworkedEntity(MetadataComponent meta, Entity? scopeEntity)
    {
        var entity = _archetypes.CreateEntity(meta.Archetype, b =>
        {
            b.Add(meta);
            if (scopeEntity != null)
            {
                var scope = new InScopeComponent(scopeEntity.Value);
                b.Add(scope);
            }
        }, local: false);

        return entity;
    }

    public void MoveToScope(Entity entity, Entity? scopeEntity)
    {
        // Entities in a scope point at it by NetworkId on clients, so a scope getting a new one would orphan them.
        if (entity.Tags.Has<ScopeEntityTag>())
            throw new InvalidOperationException("Scope entities cannot change scope.");
        if (scopeEntity is { } target && !target.Tags.Has<ScopeEntityTag>())
            throw new InvalidOperationException("Target is not a scope entity.");

        Entity? current = entity.TryGetComponent<InScopeComponent>(out var inScope) ? inScope.ScopeEntity : null;
        if (current == scopeEntity)
            return;

        if (MoveOverride is { } move)
        {
            move(entity, scopeEntity);
            return;
        }

        var meta = entity.GetComponent<MetadataComponent>();

        // Clients know the entity only once it was sent: one still tagged as locally created never reached them.
        if (IsReplicated(current) && !entity.Tags.Has<LocallyCreatedEntityTag>())
        {
            // Delete entity from the scope. Still in the old scope here, so the delete is routed to that scope's viewers.
            OnEntityDelete?.Invoke(meta.NetId, entity);
        }

        // Indexed link: replace, not mutate.
        if (scopeEntity is { } scope)
            entity.AddComponent(new InScopeComponent(scope));
        else
            entity.RemoveComponent<InScopeComponent>();

        // The entity-created system sends it to the new scope's viewers on the next tick. Nothing in the server scope is
        // ever sent, so an entity waiting there is not left marked as still to send.
        if (IsReplicated(scopeEntity))
            entity.AddTag<LocallyCreatedEntityTag>();
        else
            entity.RemoveTag<LocallyCreatedEntityTag>();

        _logger.LogDebug("Network entity {Archetype} moved to scope {Scope} as {NetId}", meta.Archetype, scopeEntity?.Id, meta.NetId);
    }

    // No scope means global, which is replicated to everyone; only the server scope is never replicated.
    private static bool IsReplicated(Entity? scopeEntity)
        => scopeEntity is not { } scope || !scope.Tags.Has<ServerScopeTag>();

    private NetworkId NextNetworkId()
    {
        var playerId = _playerIdProvider.PlayerId;
        if (playerId == null)
            throw new InvalidOperationException();

        return new NetworkId(playerId.Value, ++_nextNetworkedId);
    }

    public bool TryGetEntityByNetworkId(NetworkId netId, [NotNullWhen(true)] out Entity? entity)
    {
        var matching = _ix[netId];

        switch (matching.Count)
        {
            case 0:
                entity = null;
                return false;
            case 1:
                entity = matching[0];
                return true;
            default:
                _logger.LogError("Multiple entities found with NetworkId {NetId}. This should not happen.", netId);
                entity = null;
                return false;
        }
    }

    public NetworkId GetNetworkId(RawEntity entity)
    {
        var found = _world.GetEntityByRawEntity(entity);
        return !found.IsNull && found.TryGetComponent<MetadataComponent>(out var meta) ? meta.NetId : default;
    }

    public bool TryGetEntity(NetworkId netId, out RawEntity entity)
    {
        if (!TryGetEntityByNetworkId(netId, out var found))
        {
            entity = default;
            return false;
        }

        entity = found.Value.RawEntity;
        return true;
    }

    public void DeleteEntitiesInScope(Entity scopeEntity, bool skipSync, bool deleteScopeEntity)
    {
        if (!scopeEntity.Tags.Has<ScopeEntityTag>())
            throw new InvalidOperationException("Entity is not a scope entity.");

        // NOTE: Scope related entity deletes are not synchronized over the network because each
        // client individually already deletes all those entities on their own. Having them also
        // synchronize using the normal EcsDeleteEntity events would result in an attempt to delete
        // the same entities twice. It would also waste a whole lot of traffic.
        if (skipSync)
            _skipNetSync++;

        // NOTE: Deleting all scope entities "atomically" so that they don't accidentally become global without their
        // InScopeComponent links.
        DeleteHeldBy(scopeEntity);

        if (deleteScopeEntity)
            scopeEntity.DeleteEntity();

        if (skipSync)
            _skipNetSync--;
    }

    /// <summary>
    /// Deletes everything in a scope entity, recursively.
    /// </summary>
    private void DeleteHeldBy(Entity holder)
    {
        if (!Holds(holder))
            return;

        var held = new List<Entity>();

        Collect(holder, held, [holder.Id]);

        foreach (var entity in held)
            _commandBuffer.DeleteEntity(entity.Id);

        _commandBuffer.Playback();
    }

    /// <summary>Whether anything is inside this entity's scope at all.</summary>
    private static bool Holds(Entity entity)
        => entity.GetIncomingLinks<InScopeComponent>().Count > 0
           || entity.GetIncomingLinks<InParentAreaScopeComponent>().Count > 0
           || entity.GetIncomingLinks<InParentDimensionScopeComponent>().Count > 0;

    /// <summary>
    /// Everything in entity scope, appended deepest first.
    /// </summary>
    private static void Collect(Entity holder, List<Entity> into, HashSet<int> seen)
    {
        foreach (var link in holder.GetIncomingLinks<InScopeComponent>())
            Descend(link.Entity, into, seen);

        foreach (var link in holder.GetIncomingLinks<InParentAreaScopeComponent>())
            Descend(link.Entity, into, seen);

        foreach (var link in holder.GetIncomingLinks<InParentDimensionScopeComponent>())
            Descend(link.Entity, into, seen);
    }

    private static void Descend(Entity entity, List<Entity> into, HashSet<int> seen)
    {
        if (!seen.Add(entity.Id))
            return;

        Collect(entity, into, seen);

        into.Add(entity);
    }

    public void DeleteEntities(IReadOnlyList<Entity> entities, bool skipSync)
    {
        if (skipSync)
            _skipNetSync++;

        foreach (var entity in entities)
            _commandBuffer.DeleteEntity(entity.Id);
        _commandBuffer.Playback();

        if (skipSync)
            _skipNetSync--;
    }

    public void DeleteAllNetworkedEntities(bool skipSync)
    {
        if (skipSync)
            _skipNetSync++;
        // When we disconnect all networked entities get deleted

        _world.Query<MetadataComponent>()
            .ForEachEntity((ref _, entity) => { _commandBuffer.DeleteEntity(entity.Id); });
        _commandBuffer.Playback();

        if (skipSync)
            _skipNetSync--;
    }

    public bool TryDeleteEntity(int entityId)
    {
        if (!_world.TryGetEntityById(entityId, out var entity))
        {
            _logger.LogWarning("Attempted to delete entity {EntityId} which does not exist.", entityId);
            return false;
        }

        if (entity.Tags.Has<ScopeEntityTag>())
        {
            _logger.LogError("Attempted to delete scope entity {EntityId}. Scope entities are owned by the server.", entityId);
            return false;
        }

        if (DeleteGuard is { } mayDelete && entity.HasComponent<MetadataComponent>() && !mayDelete(entity))
        {
            _logger.LogWarning("Refused to delete {NetId}: it is not this side's to delete now.", entity.GetComponent<MetadataComponent>().NetId);
            return false;
        }

        // A scope a mod declared holds its contents the same way a relay scope does, by an
        // InScopeComponent link, and carries no ScopeEntityTag: that tag marks the scopes the relay
        // owns and refuses above, not the ones a mod declares.
        DeleteHeldBy(entity);

        // Local entities carry no MetadataComponent, so the delete broadcast in
        // OnEntityDeleteHandler skips them and only networked deletes reach clients
        entity.DeleteEntity();
        return true;
    }
}
