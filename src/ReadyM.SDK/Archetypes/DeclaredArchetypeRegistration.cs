using ReadyM.Api.ECS.Registry;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Idents;

namespace ReadyM.SDK.Archetypes;

/// <summary>
/// A shape's one archetype declaration, under its full name: every component it has and its tags. A shape bound to a
/// game's archetype declares the same; Store's seal merges it into the game's archetype.
/// </summary>
internal sealed class DeclaredArchetypeRegistration(Type shape, ComponentSet components, Type[] tags) : IArchetypeRegistration
{
    public void Register(IArchetypeRegistry registry)
    {
        var builder = new ArchetypeBuilder();

        foreach (var component in components.Types)
            builder.Add(component);

        foreach (var tag in tags)
            builder.AddTag(tag);

        if (!components.Replicated)
            builder.Unreplicated();

        registry.RegisterArchetype(new ArchetypeName(shape.FullName!), builder);
    }
}
