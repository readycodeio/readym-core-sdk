using System.ComponentModel;

namespace ReadyM.Api.Idents;

/// <summary>
/// An archetype's stable identity: saves resolve archetypes by it. Used only to register and to resolve (holders, shape
/// bindings, a save's name table), each once; everything past that uses the <see cref="ArchetypeId"/> the sealed
/// registry handed out.
/// </summary>
/// <exclude />
[EditorBrowsable(EditorBrowsableState.Never)]
public readonly record struct ArchetypeName(string Value)
{
    /// <summary>A shape's archetype is named by its full type name, so two mods cannot clash.</summary>
    public static ArchetypeName Of<TShape>() => new(typeof(TShape).FullName!);

    public override string ToString() => Value;
}
