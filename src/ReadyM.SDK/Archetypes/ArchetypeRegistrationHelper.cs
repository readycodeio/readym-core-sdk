using System.ComponentModel;
using ReadyM.Api.DI;
using ReadyM.Api.ECS.Registry;
using ReadyM.Api.Idents;

namespace ReadyM.SDK.Archetypes;

/// <summary>
/// Puts a shape's archetype registrations in the container. Public and stateless: generated code in any mod assembly
/// calls it, and the registrations are internal to the SDK.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class ArchetypeRegistrationHelper
{
    /// <summary>The shape's one archetype declaration: every component it has, and its tags.</summary>
    public static void Declare<TShape>(IDependencyContainer services, params Type[] tags)
        where TShape : struct, IArchetypeQueryable
        => services.RegisterSingleton<IArchetypeRegistration>(
            new DeclaredArchetypeRegistration(typeof(TShape), default(TShape).Components, tags));

    /// <summary>What a mixin adds to one archetype it extends.</summary>
    public static void Extend<TTarget, TShape>(IDependencyContainer services)
        where TShape : struct, IArchetypeQueryable
        => services.RegisterSingleton<IArchetypeRegistration>(
            new ExtendsArchetypeRegistration(ArchetypeName.Of<TTarget>(), OwnGenerated<TShape>()));

    /// <summary>The shape's components its own assembly declares, which are the ones the SDK generated for it.</summary>
    internal static IReadOnlyList<Type> OwnGenerated<TShape>()
        where TShape : struct, IArchetypeQueryable
        => [.. default(TShape).Components.Types.Where(component => component.Assembly == typeof(TShape).Assembly)];
}
