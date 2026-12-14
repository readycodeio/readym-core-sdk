using Microsoft.Extensions.Logging;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.ECS.Archetypes;
using ReadyM.SDK.Archetypes.Core;

namespace ReadyM.SDK.Client.Archetypes;

/// <summary>
/// Adds the components of mixins that extend the game's archetypes, registers an archetype for every replicated shape
/// the game does not bind, and fills <see cref="ArchetypeBindings"/>.
/// </summary>
internal sealed class ArchetypeExtensionRegistration(
    CoreArchetypes core,
    IEnumerable<IArchetypeShapeBindings> bindings,
    ILogger logger
)
{
    // FixMe(2026-10-18-twins-archetypes): changes and registers archetypes after Store sealed, through its late path,
    // and fills a static table. The shapes' archetypes become registrations Store receives before it seals, and a
    // holder built from the sealed Store replaces the table.
    public void ApplyFixMe(Store store)
    {
        var bound = MapArchetypeIds(store);

        var applied = ClientArchetypes.ApplyExtensions(
            store,
            shape => bound.TryGetValue(shape.FullName!, out var id) ? id : null
        );

        logger.LogDebug("Added {Count} component(s) from mod shapes to the game's archetypes", applied);

        // After the extensions, which only change archetypes the game registered: these are built whole.
        foreach (var (shape, archetype) in ClientArchetypes.RegisterReplicated(store, bound))
            bound[shape] = archetype;

        ArchetypeBindings.Use(bound);
    }

    /// <summary>Maps full Archetype type names to the assigned ArchetypeId.</summary>
    private Dictionary<string, ArchetypeId> MapArchetypeIds(IArchetypeNames names)
    {
        var bound = new Dictionary<string, ArchetypeId>
        {
            [typeof(World).FullName!] = core.WorldArchetype,
            [typeof(Area).FullName!] = core.AreaArchetype,
            [typeof(Player).FullName!] = core.PlayerArchetype,
            [typeof(Cell).FullName!] = core.CellArchetype,
            [typeof(Dimension).FullName!] = core.DimensionArchetype
        };

        foreach (var binding in bindings)
        {
            foreach (var (shape, archetype) in binding.Bindings)
            {
                bound[shape] = names.GetArchetypeId(archetype);
            }
        }

        return bound;
    }
}
