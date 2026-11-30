using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.SDK.Attributes;

namespace ReadyM.SDK.Archetypes.Core;

/// <summary>
/// A scope for one dimension: it holds the dimension's area scopes and its own entities above them. A client holds the
/// one it is in.
/// </summary>
[Archetype(Replication = Replication.OwnershipBased)]
[ExplicitComponent(typeof(DimensionScopeComponent))]
public readonly partial struct Dimension : IScope
{
    /// <summary>Which dimension this is.</summary>
    [Index]
    public partial DimensionId Id { get; set; }
}
