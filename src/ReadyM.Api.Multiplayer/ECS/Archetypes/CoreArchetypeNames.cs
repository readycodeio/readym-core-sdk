using ReadyM.Api.Idents;

namespace ReadyM.Api.Multiplayer.ECS.Archetypes;

/// <summary>
/// Stable names of the core archetypes. They are part of the save file format, so they must never change.
/// </summary>
internal static class CoreArchetypeNames
{
    public static readonly ArchetypeName World = new("World");
    public static readonly ArchetypeName Area = new("Area");
    public static readonly ArchetypeName Cell = new("Cell");
    public static readonly ArchetypeName Player = new("Player");
    public static readonly ArchetypeName Dimension = new("Dimension");
}
