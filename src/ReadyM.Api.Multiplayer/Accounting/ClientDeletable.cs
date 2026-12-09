using Friflo.Engine.ECS;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.ECS.Tags;

namespace ReadyM.Api.Multiplayer.Accounting;

internal static class ClientDeletable
{
    /// <summary>
    /// Whether the client that owns the entity may delete it itself: one that carries no ownership transfer tag, so the
    /// server never hands it to another player, and that is neither a scope entity nor a player's own entity.
    /// </summary>
    public static bool Is(Entity entity)
        => !entity.Tags.Has<AllowOwnershipTransferOnScopeEnterTag>() && !entity.Tags.Has<AllowOwnershipTransferOnScopeLeaveTag>()
           && !entity.Tags.Has<ScopeEntityTag>() && !entity.HasComponent<PlayerScopeComponent>();
}
