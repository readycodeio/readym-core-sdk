using Friflo.Engine.ECS;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Archetypes.Core;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Exceptions;

namespace ReadyM.SDK.Client.Entities;

internal class ClientEntities(EntityStore store, IEntityApi api) : IEntities
{
    private readonly ClientEntityContext _context = new(store, api);

    public EntityQuery<T> Query<T>()
        where T : struct, IArchetypeQueryable
        => new(_context);

    public World World
    {
        get
        {
            foreach (var world in Query<World>())
            {
                return world;
            }

            throw new InvalidEntityException("World entity has not yet been created.");
        }
    }

    public T Create<T>() where T : struct, IArchetype
        => new() { Handle = new EntityHandle(api.Create(typeof(T), default(T).Components), api) };

#if NET
    public bool Delete<T>(in T shape) where T : IEntityShape, allows ref struct => api.Delete(shape.Handle.RawEntity);
#else
    public bool Delete<T>(in T shape) where T : IEntityShape => api.Delete(shape.Handle.RawEntity);
#endif

    public bool TryGetScope<TShape, TScope>(in TShape shape, out TScope scope)
#if NET
        where TShape : struct, IEntityShape, allows ref struct
#else
        where TShape : struct, IEntityShape
#endif
        where TScope : struct, IArchetypeQueryable, IScope
        => ScopeLookup.TryFind(api, shape.Handle, out scope);
    
    public bool TryGetScope<TScope>(in EntityHandle handle, out TScope scope)
        where TScope : struct, IArchetypeQueryable, IScope
        => ScopeLookup.TryFind(api, handle, out scope);

    public EntityQuery<T1, T2> Query<T1, T2>()
        where T1 : struct, IArchetypeQueryable
        where T2 : struct, IArchetypeMixin
        => new(_context);

    public EntityQuery<T1, T2, T3> Query<T1, T2, T3>()
        where T1 : struct, IArchetypeQueryable
        where T2 : struct, IArchetypeMixin
        where T3 : struct, IArchetypeMixin
        => new(_context);

    public EntityQuery<T1, T2, T3, T4> Query<T1, T2, T3, T4>()
        where T1 : struct, IArchetypeQueryable
        where T2 : struct, IArchetypeMixin
        where T3 : struct, IArchetypeMixin
        where T4 : struct, IArchetypeMixin
        => new(_context);

    public EntityQuery<T1, T2, T3, T4, T5> Query<T1, T2, T3, T4, T5>()
        where T1 : struct, IArchetypeQueryable
        where T2 : struct, IArchetypeMixin
        where T3 : struct, IArchetypeMixin
        where T4 : struct, IArchetypeMixin
        where T5 : struct, IArchetypeMixin
        => new(_context);

    public EntityQuery<T1, T2, T3, T4, T5, T6> Query<T1, T2, T3, T4, T5, T6>()
        where T1 : struct, IArchetypeQueryable
        where T2 : struct, IArchetypeMixin
        where T3 : struct, IArchetypeMixin
        where T4 : struct, IArchetypeMixin
        where T5 : struct, IArchetypeMixin
        where T6 : struct, IArchetypeMixin
        => new(_context);

    public bool TryLookup<T, TKey>(TKey key, out T shape)
        where T : struct, IArchetypeQueryable, IIndexed<TKey>
    {
        // On the shape's own struct type: a constrained call, so nothing is boxed
        var finder = new EntityApiIndexFinder<TKey>(api);

        if (default(T).TryFind(ref finder, key, out var entity))
        {
            shape = new T { Handle = new EntityHandle(entity, api) };
            return true;
        }

        shape = default;
        return false;
    }

    public void LookupAll<T, TKey>(TKey key, List<T> into)
        where T : struct, IArchetypeQueryable, IIndexed<TKey>
    {
        var finder = new EntityApiAllIndexFinder<TKey>(api);
        default(T).TryFind(ref finder, key, out _);
        if (finder.Found is not { } found)
            return;

        for (var i = 0; i < found.Count; i++)
            into.Add(new T { Handle = new EntityHandle(found[i], api) });

        found.Return();
    }

    public T Create<T>(Scope scope) where T : struct, IArchetype
        => new() { Handle = new EntityHandle(api.Create(typeof(T), default(T).Components, scope.Handle.RawEntity), api) };
}