using ReadyM.Api.Idents;
using ReadyM.Native.Container;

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

    /// <summary>Resolves an archetype to its name; false for an id no archetype has.</summary>
    bool TryGetName(ArchetypeId archetypeId, out ArchetypeName name);
}

/// <summary>
/// ArchetypeRegistry's <see cref="IArchetypeNames.TryGetArchetypeId"/> across the boundary, 1 for found.
/// </summary>
internal unsafe delegate byte TryGetArchetypeIdDelegate(NativeString256 name, ArchetypeId* archetypeId);

/// <summary>ArchetypeRegistry's <see cref="IArchetypeNames.TryGetName"/> across the boundary, 1 for found.</summary>
internal unsafe delegate byte TryGetNameDelegate(ArchetypeId archetypeId, NativeString256* name);
