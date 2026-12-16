using System;
using System.Collections.Generic;
using Friflo.Engine.ECS;
using ReadyM.Api.ECS.Registry;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.ECS.Registry;

namespace ReadyM.Api.Multiplayer.ECS.Archetypes;

internal sealed class DefaultAreaArchetypeRegistration(IAreaComponentRegistry areaComponentRegistry) : IArchetypeRegistration, IArchetypeShapeBindings
{
    /// <summary>The SDK's Area shape is this archetype.</summary>
    public IEnumerable<(string Shape, ArchetypeName Archetype)> Bindings => [(ArchetypeShapes.Area, CoreArchetypeNames.Area)];

    private class RegisterAreaComponentsCallback(ArchetypeBuilder builder) : IAreaComponentRegistryCallback
    {
        public void AcceptModComponent(IAreaComponentRegistry registry, ModComponentInfo info, string typeFullName)
            => throw new NotSupportedException(
                $"{nameof(AcceptModComponent)} is not supported here: the area archetype is fixed at build time, and a mod cannot add to it. "
                + $"Offending component: {typeFullName}.");

        public void AcceptComponent<T>(IAreaComponentRegistry registry, T defaultValue = default)
            where T : struct, IComponent
        {
            builder.Add(defaultValue);
        }
    }

    public void Register(IArchetypeRegistry registry)
        => registry.RegisterArchetype(CoreArchetypeNames.Area, new ArchetypeBuilder()
            .Add<MetadataComponent>()
            .Add<AreaScopeComponent>()
            .Add<InParentDimensionScopeComponent>()
            .Add<EmptyScopeDeletionComponent>()
            .AddTag<ScopeEntityTag>()
            .With(b => areaComponentRegistry.Accept(new RegisterAreaComponentsCallback(b))));
}
