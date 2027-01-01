using System;
using System.Collections.Generic;
using Friflo.Engine.ECS;
using ReadyM.Api.ECS.Registry;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.ECS.Registry;

namespace ReadyM.Api.Multiplayer.ECS.Archetypes;

internal sealed class DefaultPlayerArchetypeRegistration(IPlayerComponentRegistry playerComponentRegistry) : IArchetypeRegistration, IArchetypeShapeBindings
{
    /// <summary>The SDK's Player shape is this archetype.</summary>
    public IEnumerable<(string Shape, ArchetypeName Archetype)> Bindings => [(ArchetypeShapes.Player, CoreArchetypeNames.Player)];

    private class RegisterPlayerComponentsCallback(ArchetypeBuilder builder) : IPlayerComponentRegistryCallback
    {
        public void AcceptModComponent(IPlayerComponentRegistry registry, ModComponentInfo info, string typeFullName)
            => throw new NotSupportedException(
                $"{nameof(AcceptModComponent)} is not supported here: the player archetype is fixed at build time, and a mod cannot add to it. "
                + $"Offending component: {typeFullName}.");

        public void AcceptComponent<T>(IPlayerComponentRegistry registry, T defaultValue = default)
            where T : struct, IComponent
        {
            builder.Add(defaultValue);
        }
    }

    public void Register(IArchetypeRegistry registry)
        => registry.RegisterArchetype(CoreArchetypeNames.Player, new ArchetypeBuilder()
            .Add<MetadataComponent>()
            .Add<PlayerScopeComponent>()
            .Add<CharacterListComponent>()
            .AddTag<ScopeEntityTag>()
            .With(b => playerComponentRegistry.Accept(new RegisterPlayerComponentsCallback(b))));
}
