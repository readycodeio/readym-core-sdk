using ReadyM.Api.Idents;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Chunks;
using ReadyM.SDK.Entities;

namespace ReadyM.SDK.Server.Entities;

/// <summary>
/// What a server query needs of the entity API, so the one over the 1.0 host pointers and the one over the host ABI
/// both drive <see cref="EntityQuery{T}"/> and <see cref="ScopedQuery{T}"/>.
/// </summary>
internal interface IServerQueries : IEntityApi, IChunkSource
{
    // Both bases declare these; one implementation answers both, and a caller means this one
    new void EnterQuery();
    new void LeaveQuery();

    /// <summary>Every entity carrying the whole component set.</summary>
    EntityBuffer CollectMatching(ComponentSet components);

    /// <summary>The matching entities of a dimension when one is given, else those the scope holds.</summary>
    EntityBuffer CollectScoped(Scope scope, DimensionId? dimension, ComponentSet components);
}
