using ReadyM.Api.ECS.Registry;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Saves;

namespace ReadyM.Api.Multiplayer.ECS.Archetypes;

/// <summary>
/// The dimension scope's archetype.
/// </summary>
internal sealed class DefaultDimensionArchetypeRegistration : IArchetypeRegistration
{
    public ArchetypeId DimensionArchetype { get; private set; }

    public void Register(IArchetypeRegistry registry)
        => DimensionArchetype = registry.RegisterArchetype(CoreArchetypeNames.Dimension, new ArchetypeBuilder()
            .Add<MetadataComponent>()
            .Add<DimensionScopeComponent>()
            .Add(new SaveLayerComponent(SaveLayer.Dimension))
            .AddTag<ScopeEntityTag>());
}
