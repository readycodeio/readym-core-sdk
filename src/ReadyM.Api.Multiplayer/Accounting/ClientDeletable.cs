using Friflo.Engine.ECS;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.ECS.Tags;

namespace ReadyM.Api.Multiplayer.Accounting;

internal static class ClientDeletable
{
    /// <summary>
    /// True if the client that owns the entity is allowed to delete it. That is the case when the entity has no
    /// ownership transfer tag, is not a scope entity and is not a player's own entity.
    /// </summary>
    public static bool Is(Entity entity)
        => !entity.Tags.Has<AllowOwnershipTransferOnScopeEnterTag>() && !entity.Tags.Has<AllowOwnershipTransferOnScopeLeaveTag>()
           && !entity.Tags.Has<ScopeEntityTag>() && !entity.HasComponent<PlayerScopeComponent>();
}
