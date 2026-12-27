using System.Diagnostics.CodeAnalysis;
using Friflo.Engine.ECS;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.ECS.Managers;
using ReadyM.Api.Multiplayer.ECS.Values;

namespace ReadyM.SDK.TestHarness;

/// <summary>The networked entities a test says there are, for serializing references to them without a world.</summary>
internal sealed class FakeNetworkedEntities : INetworkedEntityManager
{
    private readonly Dictionary<NetworkId, RawEntity> _byId = [];

    /// <summary>How many times an entity was looked up by its network id.</summary>
    public int Lookups { get; private set; }

    public void Add(NetworkId id, RawEntity entity) => _byId.Add(id, entity);

    public NetworkId GetNetworkId(RawEntity entity) => _byId.FirstOrDefault(known => known.Value == entity).Key;

    public bool TryGetEntity(NetworkId netId, out RawEntity entity)
    {
        Lookups++;
        return _byId.TryGetValue(netId, out entity);
    }

    public event Action<NetworkId, Entity>? OnEntityDelete
    {
        add => throw new NotSupportedException();
        remove => throw new NotSupportedException();
    }

    public void SetNextNetworkedId(uint nextId) => throw new NotSupportedException();

    public bool IsNetworkEntityDeleted(NetworkId netId) => throw new NotSupportedException();

    public (Entity Entity, NetworkId NetId) CreateNetworkedEntity(
        ArchetypeId archetypeId, Entity? scopeEntity, Action<EntityBuilder>? setComponents = null, PlayerId? ownerOverride = null)
        => throw new NotSupportedException();

    public Entity CreateRemoteNetworkedEntity(MetadataComponent meta, Entity? scopeEntity) => throw new NotSupportedException();

    public void MoveToScope(Entity entity, Entity? scopeEntity) => throw new NotSupportedException();

    public bool TryGetEntityByNetworkId(NetworkId netId, [NotNullWhen(true)] out Entity? entity) => throw new NotSupportedException();

    public void DeleteEntitiesInScope(Entity scopeEntity, bool skipSync, bool deleteScopeEntity) => throw new NotSupportedException();

    public void DeleteAllNetworkedEntities(bool skipSync) => throw new NotSupportedException();

    public void DeleteEntities(IReadOnlyList<Entity> entities, bool skipSync) => throw new NotSupportedException();

    public bool TryDeleteEntity(int entityId) => throw new NotSupportedException();
}
