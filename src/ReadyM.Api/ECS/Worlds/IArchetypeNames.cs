using ReadyM.Api.Idents;

namespace ReadyM.Api.ECS.Worlds;

/// <summary>
/// Lookups between archetype names and the <see cref="ArchetypeId"/>s the sealed registry assigned to them. The two by
/// name throw before the seal.
/// </summary>
internal interface IArchetypeNames
{
    /// <summary>Resolves a name to its archetype; throws naming a name no archetype was registered under.</summary>
    ArchetypeId GetArchetypeId(ArchetypeName name);

    /// <summary>Resolves a name to its archetype; false when no archetype was registered under it.</summary>
    bool TryGetArchetypeId(ArchetypeName name, out ArchetypeId archetypeId);

    // FixMe(2026-10-18-twins-archetypes): the late path can leave an archetype unnamed. It goes, and the doc says
    // false for an unknown id only.
    /// <summary>Resolves an archetype to its name; false for an unknown archetype, or one the late path registered unnamed.</summary>
    bool TryGetName(ArchetypeId archetypeId, out ArchetypeName name);
}
