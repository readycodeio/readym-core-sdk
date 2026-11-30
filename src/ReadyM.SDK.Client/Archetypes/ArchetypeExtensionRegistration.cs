using Microsoft.Extensions.Logging;
using ReadyM.Api.ECS.Registry;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.ECS.Archetypes;
using ReadyM.SDK.Archetypes.Core;

namespace ReadyM.SDK.Client.Archetypes;

/// <summary>
/// Runs <see cref="IArchetypeRegistry.ModifyArchetype"/> to collect components of mixins
/// that extend the built-in archetypes (World, Area, Cell, Player, Dimension).
/// </summary>
internal sealed class ArchetypeExtensionRegistration(
    DefaultWorldArchetypeRegistration world,
    DefaultAreaArchetypeRegistration area,
    DefaultPlayerArchetypeRegistration player,
    DefaultCellArchetypeRegistration cell,
    DefaultDimensionArchetypeRegistration dimension,
    IEnumerable<IArchetypeShapeBindings> bindings,
    ILogger logger
) : IArchetypeRegistration
{
    public void Register(IArchetypeRegistry registry)
    {
        var bound = MapArchetypeIds();

        var applied = ClientArchetypes.ApplyExtensions(
            registry,
            shape => bound.TryGetValue(shape.FullName!, out var id) ? id : null
        );

        logger.LogDebug("Added {Count} component(s) from mod shapes to the game's archetypes", applied);

        // After the extensions, which only change archetypes the game registered: these are built whole.
        foreach (var (shape, archetype) in ClientArchetypes.RegisterReplicated(registry, bound))
            bound[shape] = archetype;

        ArchetypeBindings.Use(bound);
    }

    /// <summary>Maps full Archetype type names to the assigned ArchetypeId.</summary>
    private Dictionary<string, ArchetypeId> MapArchetypeIds()
    {
        var bound = new Dictionary<string, ArchetypeId>
        {
            [typeof(World).FullName!] = world.WorldArchetype,
            [typeof(Area).FullName!] = area.AreaArchetype,
            [typeof(Player).FullName!] = player.PlayerArchetype,
            [typeof(Cell).FullName!] = cell.CellArchetype,
            [typeof(Dimension).FullName!] = dimension.DimensionArchetype
        };

        foreach (var binding in bindings)
        {
            foreach (var (shape, archetype) in binding.Bindings)
            {
                bound[shape] = archetype;
            }
        }

        return bound;
    }
}