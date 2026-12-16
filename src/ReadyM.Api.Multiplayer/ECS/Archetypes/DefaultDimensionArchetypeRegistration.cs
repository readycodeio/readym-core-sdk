using System.Collections.Generic;
using ReadyM.Api.ECS.Registry;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Saves;

namespace ReadyM.Api.Multiplayer.ECS.Archetypes;

/// <summary>
/// The dimension scope's archetype.
/// </summary>
internal sealed class DefaultDimensionArchetypeRegistration : IArchetypeRegistration, IArchetypeShapeBindings
{
    /// <summary>The SDK's Dimension shape is this archetype.</summary>
    public IEnumerable<(string Shape, ArchetypeName Archetype)> Bindings => [(ArchetypeShapes.Dimension, CoreArchetypeNames.Dimension)];

    public void Register(IArchetypeRegistry registry)
        => registry.RegisterArchetype(CoreArchetypeNames.Dimension, new ArchetypeBuilder()
            .Add<MetadataComponent>()
            .Add<DimensionScopeComponent>()
            .Add(new SaveLayerComponent(SaveLayer.Dimension))
            .AddTag<ScopeEntityTag>());
}
