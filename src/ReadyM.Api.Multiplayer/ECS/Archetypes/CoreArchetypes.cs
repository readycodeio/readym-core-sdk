using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Idents;

namespace ReadyM.Api.Multiplayer.ECS.Archetypes;

/// <summary>The core archetypes' ids, looked up once from the sealed registry.</summary>
internal sealed class CoreArchetypes(IArchetypeNames names)
{
    public ArchetypeId WorldArchetype { get; } = names.GetArchetypeId(CoreArchetypeNames.World);
    public ArchetypeId AreaArchetype { get; } = names.GetArchetypeId(CoreArchetypeNames.Area);
    public ArchetypeId CellArchetype { get; } = names.GetArchetypeId(CoreArchetypeNames.Cell);
    public ArchetypeId PlayerArchetype { get; } = names.GetArchetypeId(CoreArchetypeNames.Player);
    public ArchetypeId DimensionArchetype { get; } = names.GetArchetypeId(CoreArchetypeNames.Dimension);
}
