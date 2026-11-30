using Friflo.Engine.ECS;

namespace ReadyM.Api.Multiplayer.ECS.Components;

/// <summary>
/// The options a dimension was created with, on its scope entity. Server-only.
/// </summary>
internal struct DimensionOptionsComponent : IComponent
{
    public bool Persistent;

    public bool Seed;

    public bool DestroyWhenEmpty;
}
