using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Friflo.Engine.ECS;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.ECS.Values;

namespace ReadyM.Api.Multiplayer.ECS.Managers;

internal interface INetworkedEntityManager
{
    event Action<NetworkId, Entity>? OnEntityDelete;

    void SetNextNetworkedId(uint nextId);
    bool IsNetworkEntityDeleted(NetworkId netId);
    (Entity Entity, NetworkId NetId) CreateNetworkedEntity(
        ArchetypeId archetypeId,
        Entity? scopeEntity,
        Action<EntityBuilder>? setComponents = null,
        PlayerId? ownerOverride = null);
    Entity CreateRemoteNetworkedEntity(MetadataComponent meta, Entity? scopeEntity);

    /// <summary>
    /// Moves a networked entity into <paramref name="scopeEntity"/>, or to global when it is null.
    /// </summary>
    void MoveToScope(Entity entity, Entity? scopeEntity);
    bool TryGetEntityByNetworkId(NetworkId netId, [NotNullWhen(true)] out Entity? entity);

    /// <summary>The entity's network id; the default for none, and for one that is deleted or not networked.</summary>
    NetworkId GetNetworkId(RawEntity entity);

    /// <summary>The entity with this network id; false, and the default, when it is not here.</summary>
    bool TryGetEntity(NetworkId netId, out RawEntity entity);

    void DeleteEntitiesInScope(Entity scopeEntity, bool skipSync, bool deleteScopeEntity);
    void DeleteAllNetworkedEntities(bool skipSync);
    void DeleteEntities(IReadOnlyList<Entity> entities, bool skipSync);
    bool TryDeleteEntity(int entityId);
}
