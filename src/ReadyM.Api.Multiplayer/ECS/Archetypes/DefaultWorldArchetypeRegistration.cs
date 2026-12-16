using System;
using System.Collections.Generic;
using Friflo.Engine.ECS;
using ReadyM.Api.ECS.Registry;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.ECS.Registry;

namespace ReadyM.Api.Multiplayer.ECS.Archetypes;

internal sealed class DefaultWorldArchetypeRegistration(IWorldComponentRegistry worldComponentRegistry) : IArchetypeRegistration, IArchetypeShapeBindings
{
    /// <summary>The SDK's World shape is this archetype.</summary>
    public IEnumerable<(string Shape, ArchetypeName Archetype)> Bindings => [(ArchetypeShapes.World, CoreArchetypeNames.World)];

    private class RegisterWorldComponentsCallback(ArchetypeBuilder builder) : IWorldComponentRegistryCallback
    {
    	// FIXME: that is not true
        public void AcceptModComponent(IWorldComponentRegistry registry, ModComponentInfo info, string typeFullName)
            => throw new NotSupportedException(
                $"{nameof(AcceptModComponent)} is not supported here: the world archetype is fixed at build time, and a mod cannot add to it. "
                + $"Offending component: {typeFullName}.");

        public void AcceptComponent<T>(IWorldComponentRegistry registry, T defaultValue = default)
            where T : struct, IComponent
        {
            builder.Add(defaultValue);
        }
    }

    public void Register(IArchetypeRegistry registry)
        => registry.RegisterArchetype(CoreArchetypeNames.World, new ArchetypeBuilder()
            .Add<MetadataComponent>()
            .AddTag<ScopeEntityTag>() // FIXME (Kuba): The world entity is not a scope, this tag here is to prevent being included in ownership transfer queries
            .With(b => worldComponentRegistry.Accept(new RegisterWorldComponentsCallback(b))));
}
