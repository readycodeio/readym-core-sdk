using ReadyM.Api.ECS.Registry;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Idents;

namespace ReadyM.SDK.Archetypes;

/// <summary>What an [Extends] mixin adds to its target; Store folds it in at its seal, whatever order the two registered in.</summary>
/// <remarks>One type per target and mixin, since the container keeps one instance registration per implementation type.</remarks>
internal sealed class ExtendsArchetypeRegistration<TTarget, TShape> : IArchetypeRegistration
    where TShape : struct, IArchetypeQueryable
{
    public void Register(IArchetypeRegistry registry)
    {
        var components = ArchetypeRegistrationHelper.OwnGenerated<TShape>();

        registry.ModifyArchetype(ArchetypeName.Of<TTarget>(), added =>
        {
            foreach (var component in components)
                added.Add(component);
        });
    }
}
