using ReadyM.Api.ECS.Registry;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Idents;

namespace ReadyM.SDK.Archetypes;

/// <summary>What an [Extends] mixin adds to its target; Store folds it in at its seal, whatever order the two registered in.</summary>
internal sealed class ExtendsArchetypeRegistration(ArchetypeName target, IReadOnlyList<Type> components) : IArchetypeRegistration
{
    public void Register(IArchetypeRegistry registry)
        => registry.ModifyArchetype(target, added =>
        {
            foreach (var component in components)
                added.Add(component);
        });
}
