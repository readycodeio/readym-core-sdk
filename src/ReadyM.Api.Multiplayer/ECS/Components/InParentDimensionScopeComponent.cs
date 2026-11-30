using Friflo.Engine.ECS;
using Friflo.Json.Fliox;

namespace ReadyM.Api.Multiplayer.ECS.Components;

/// <summary>
/// A link component placed on an area scope entity that references the scope entity of its dimension. Server-only: a client holds one dimension.
/// </summary>
internal struct InParentDimensionScopeComponent(Entity parentDimensionScopeEntity) : ILinkComponent
{
    [Ignore]
    public Entity ParentDimensionScopeEntity = parentDimensionScopeEntity;

    public Entity GetIndexedValue() => ParentDimensionScopeEntity;
}
