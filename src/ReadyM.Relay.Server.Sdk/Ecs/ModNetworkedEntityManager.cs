using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Friflo.Engine.ECS;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.ECS.Managers;
using ReadyM.Api.Multiplayer.ECS.Values;
using ReadyM.Api.Multiplayer.Interop;
using ReadyM.Relay.Server.Sdk.Ecs.Components;

namespace ReadyM.Relay.Server.Sdk.Ecs;

/// <summary>
/// The managed mod side's entity manager. It finds a stored entity's network id, and an entity by its network id,
/// through the query engine. Creating, moving and deleting entities is the AOT side's, so the rest throws.
/// </summary>
internal sealed class ModNetworkedEntityManager(ModAllComponentRegistry components, ModUnifiedComponentQueryEngine engine)
    : INetworkedEntityManager
{
    public event Action<NetworkId, Entity>? OnEntityDelete
    {
        add => throw OnlyOnTheAotSide();
        remove => throw OnlyOnTheAotSide();
    }

    public unsafe NetworkId GetNetworkId(RawEntity entity)
    {
        ComponentSlot slot;
        engine.GetComponentSlot(entity, matchRevision: 1, components.GetComponentId<MetadataComponent>(), &slot);
        return slot.Found() ? Unsafe.AsRef<MetadataComponent>((void*)slot.Data).NetId : default;
    }

    public unsafe bool TryGetEntity(NetworkId netId, out RawEntity entity)
    {
        RawEntity found;
        var result = engine.FindByIndex(components.GetComponentId<MetadataComponent>(), &netId, sizeof(NetworkId), &found);
        entity = found;
        return result == IndexResult.Done;
    }

    public void SetNextNetworkedId(uint nextId) => throw OnlyOnTheAotSide();

    public bool IsNetworkEntityDeleted(NetworkId netId) => throw OnlyOnTheAotSide();

    public (Entity Entity, NetworkId NetId) CreateNetworkedEntity(
        ArchetypeId archetypeId, Entity? scopeEntity, Action<EntityBuilder>? setComponents = null, PlayerId? ownerOverride = null)
        => throw OnlyOnTheAotSide();

    public Entity CreateRemoteNetworkedEntity(MetadataComponent meta, Entity? scopeEntity) => throw OnlyOnTheAotSide();

    public void MoveToScope(Entity entity, Entity? scopeEntity) => throw OnlyOnTheAotSide();

    public bool TryGetEntityByNetworkId(NetworkId netId, [NotNullWhen(true)] out Entity? entity) => throw OnlyOnTheAotSide();

    public void DeleteEntitiesInScope(Entity scopeEntity, bool skipSync, bool deleteScopeEntity) => throw OnlyOnTheAotSide();

    public void DeleteAllNetworkedEntities(bool skipSync) => throw OnlyOnTheAotSide();

    public void DeleteEntities(IReadOnlyList<Entity> entities, bool skipSync) => throw OnlyOnTheAotSide();

    public bool TryDeleteEntity(int entityId) => throw OnlyOnTheAotSide();

    private static NotSupportedException OnlyOnTheAotSide([CallerMemberName] string member = "")
        => new($"{member} is the AOT side's: the managed mod side holds no world of its own.");
}
