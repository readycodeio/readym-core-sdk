using ReadyM.Api.ECS.Registry;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Idents;

namespace ReadyM.SDK.Archetypes;

/// <summary>
/// A shape's one archetype declaration, under its full name: every component it has and its tags. A shape bound to a
/// game's archetype declares the same; ArchetypeRegistry's seal merges it into the game's archetype.
/// </summary>
/// <remarks>One type per shape, since the container keeps one instance registration per implementation type.</remarks>
internal sealed class DeclaredArchetypeRegistration<TShape>(Type[] tags) : IArchetypeRegistration
    where TShape : struct, IArchetypeQueryable
{
    public void Register(IArchetypeRegistry registry)
    {
        var components = default(TShape).Components;
        var builder = new ArchetypeBuilder();

        foreach (var component in components.Types)
            builder.Add(component);

        foreach (var tag in tags)
            builder.AddTag(tag);

        if (!components.Replicated)
            builder.Unreplicated();

        registry.RegisterArchetype(ArchetypeName.Of<TShape>(), builder);
    }
}
