using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Entities;

namespace ReadyM.SDK.Client.Entities;

/// <summary>The entities this client can see: query, look up, create and delete them.</summary>
public interface IEntities : IEntitiesBase
{
    /// <summary>
    /// Every entity of a shape. A plain foreach walks it by view, and <c>.Entities()</c> walks it by entity: see
    /// <see cref="EntityQuery{T}"/>.
    /// </summary>
#if NET
    [Neo.IronLua.LuaProperty]
#endif
    EntityQuery<T> Query<T>() where T : struct, IArchetypeQueryable;

    /// <summary>
    /// Removes the entity a shape names: an archetype, a mixin, or, where the runtime has them, the
    /// chunk view of either. False when it was already gone.
    /// </summary>
    /// <remarks>
    /// Inside a walk by view the removal is held until the loop ends; inside a walk by entity alone it is immediate. The anti-constraint is the only part
    /// that differs by target, and a netstandard2.0 build has no chunk views to pass anyway.
    /// </remarks>
#if NET
    bool Delete<T>(in T shape) where T : IEntityShape, allows ref struct;
#else
    bool Delete<T>(in T shape) where T : IEntityShape;
#endif

    /// <summary>Every entity carrying all 2 shapes, walked the same way a single one is.</summary>
#if NET
    [Neo.IronLua.LuaProperty]
#endif
    EntityQuery<T1, T2> Query<T1, T2>()
        where T1 : struct, IArchetypeQueryable
        where T2 : struct, IArchetypeMixin;

    /// <summary>Every entity carrying all 3 shapes, walked the same way a single one is.</summary>
#if NET
    [Neo.IronLua.LuaProperty]
#endif
    EntityQuery<T1, T2, T3> Query<T1, T2, T3>()
        where T1 : struct, IArchetypeQueryable
        where T2 : struct, IArchetypeMixin
        where T3 : struct, IArchetypeMixin;

    /// <summary>Every entity carrying all 4 shapes, walked the same way a single one is.</summary>
#if NET
    [Neo.IronLua.LuaProperty]
#endif
    EntityQuery<T1, T2, T3, T4> Query<T1, T2, T3, T4>()
        where T1 : struct, IArchetypeQueryable
        where T2 : struct, IArchetypeMixin
        where T3 : struct, IArchetypeMixin
        where T4 : struct, IArchetypeMixin;

    /// <summary>Every entity carrying all 5 shapes, walked the same way a single one is.</summary>
#if NET
    [Neo.IronLua.LuaProperty]
#endif
    EntityQuery<T1, T2, T3, T4, T5> Query<T1, T2, T3, T4, T5>()
        where T1 : struct, IArchetypeQueryable
        where T2 : struct, IArchetypeMixin
        where T3 : struct, IArchetypeMixin
        where T4 : struct, IArchetypeMixin
        where T5 : struct, IArchetypeMixin;

    /// <summary>Every entity carrying all 6 shapes, walked the same way a single one is.</summary>
#if NET
    [Neo.IronLua.LuaProperty]
#endif
    EntityQuery<T1, T2, T3, T4, T5, T6> Query<T1, T2, T3, T4, T5, T6>()
        where T1 : struct, IArchetypeQueryable
        where T2 : struct, IArchetypeMixin
        where T3 : struct, IArchetypeMixin
        where T4 : struct, IArchetypeMixin
        where T5 : struct, IArchetypeMixin
        where T6 : struct, IArchetypeMixin;
}