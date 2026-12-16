using ReadyM.Api.ECS.Registry;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Idents;

namespace ReadyM.SDK.Archetypes;

/// <summary>
/// What an [Extends] mixin adds to its target, every component it has; ArchetypeRegistry folds it in at its seal,
/// whatever order the two registered in.
/// </summary>
/// <remarks>One type per target and mixin, since the container keeps one instance registration per implementation type.</remarks>
internal sealed class ExtendsArchetypeRegistration<TTarget, TShape> : IArchetypeRegistration
    where TShape : struct, IArchetypeQueryable
{
    public void Register(IArchetypeRegistry registry)
    {
        var components = default(TShape).Components.Types;

        // Merged, so a component the target already has is not added twice
        registry.ModifyArchetype(ArchetypeName.Of<TTarget>(), target =>
        {
            var mixin = new ArchetypeBuilder();

            foreach (var component in components)
                mixin.Add(component);

            mixin.MergeInto(target);
        });
    }
}
