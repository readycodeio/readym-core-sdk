using System.ComponentModel;
using ReadyM.Api.Idents;

namespace ReadyM.SDK.Client.Archetypes;

/// <summary>
/// The client's shape-to-id table, filled by <see cref="ArchetypeExtensionRegistration.ApplyFixMe"/> once the late path
/// has run.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class ArchetypeBindings
{
    // FixMe(2026-10-18-twins-archetypes): a static table filled after the build. A holder built from the sealed Store
    // replaces it, like CoreArchetypes.
    private static IReadOnlyDictionary<string, ArchetypeId> _bound =
        new Dictionary<string, ArchetypeId>();

    // FixMe(2026-10-18-twins-archetypes): fills the static table after the build. It goes with the table.
    internal static void Use(IReadOnlyDictionary<string, ArchetypeId> bound) => _bound = bound;

    internal static ArchetypeId? Of(Type shape)
        => shape.FullName is { } name && _bound.TryGetValue(name, out var id) ? id : null;
}
