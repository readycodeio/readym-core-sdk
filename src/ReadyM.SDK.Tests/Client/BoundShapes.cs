using ReadyM.Api.ECS.Registry;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Idents;
using ReadyM.SDK.Archetypes;

namespace ReadyM.SDK.Tests.Client;

/// <summary>
/// What a game does for its shapes: registers each one's archetype under its full name while Store is built, then
/// binds each shape to the id the sealed store handed out.
/// </summary>
internal sealed class BoundShapes(params Type[] shapes) : IArchetypeRegistration
{
    public void Register(IArchetypeRegistry registry)
    {
        foreach (var shape in shapes)
        {
            var own = ((IArchetypeQueryable)Activator.CreateInstance(shape)!).Components;
            var builder = new ArchetypeBuilder();

            foreach (var type in ArchetypeRegistry.SetFor(shape, own).Types)
                builder.Add(type);

            registry.RegisterArchetype(new ArchetypeName(shape.FullName!), builder);
        }
    }

    /// <summary>Each shape's archetype by its full name, looked up once from the sealed store.</summary>
    public Dictionary<string, ArchetypeId> Bind(IArchetypeNames names)
        => shapes.ToDictionary(
            shape => shape.FullName!,
            shape => names.GetArchetypeId(new ArchetypeName(shape.FullName!)));
}
