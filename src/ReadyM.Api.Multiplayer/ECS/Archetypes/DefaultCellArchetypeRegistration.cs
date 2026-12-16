using System;
using System.Collections.Generic;
using Friflo.Engine.ECS;
using ReadyM.Api.ECS.Registry;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.ECS.Registry;

namespace ReadyM.Api.Multiplayer.ECS.Archetypes;

internal sealed class DefaultCellArchetypeRegistration(ICellComponentRegistry cellComponentRegistry) : IArchetypeRegistration, IArchetypeShapeBindings
{
    /// <summary>The SDK's Cell shape is this archetype.</summary>
    public IEnumerable<(string Shape, ArchetypeName Archetype)> Bindings => [(ArchetypeShapes.Cell, CoreArchetypeNames.Cell)];

    private class RegisterCellComponentsCallback(ArchetypeBuilder builder) : ICellComponentRegistryCallback
    {
        public void AcceptModComponent(ICellComponentRegistry registry, ModComponentInfo info, string typeFullName)
            => throw new NotSupportedException(
                $"{nameof(AcceptModComponent)} is not supported here: the cell archetype is fixed at build time, and a mod cannot add to it. "
                + $"Offending component: {typeFullName}.");

        public void AcceptComponent<T>(ICellComponentRegistry registry, T defaultValue = default)
            where T : struct, IComponent
        {
            builder.Add(defaultValue);
        }
    }

    public void Register(IArchetypeRegistry registry)
        => registry.RegisterArchetype(
            CoreArchetypeNames.Cell,
            new ArchetypeBuilder()
                .Add<MetadataComponent>()
                .Add<CellScopeComponent>()
                .Add<InParentAreaScopeComponent>()
                .Add<EmptyScopeDeletionComponent>()
                .AddTag<ScopeEntityTag>()
                .With(b => cellComponentRegistry.Accept(new RegisterCellComponentsCallback(b))));
}
