using System.ComponentModel;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Entities;
#if NET
using ReadyM.SDK.Chunks;
#endif

namespace ReadyM.SDK.Client.Entities;

/// <summary>
/// Every entity a scope holds that carries all 2 shapes. A plain foreach walks by view when the shapes are known.
/// <see cref="Entities"/> walks by entity.
/// </summary>
public readonly struct ScopedQuery<T1, T2>
    where T1 : struct, IArchetypeQueryable
    where T2 : struct, IArchetypeMixin
{
    private readonly ClientEntityContext? _api;
    private readonly Scope _scope;

    // Combined once per instantiation: Combine allocates, and a query must not.
    private static readonly ComponentSet Components = ComponentSet.Combine(default(T1).Components, default(T2).Components);

    internal ScopedQuery(ClientEntityContext? api, Scope scope)
    {
        _api = api;
        _scope = scope;
    }

    /// <summary>
    /// Walks the query by entity: the loop variable is a tuple of the shapes, which outlives the loop. The ids are collected when
    /// the loop starts and the loop opens no query scope, so its body may create and delete entities: one created
    /// in it is not visited, and one deleted before the walk reaches it is skipped.
    /// </summary>
    public EntityWalk Entities() => new(_api?.Api, _scope);

#if NET
    [EditorBrowsable(EditorBrowsableState.Never)]
    public ScopedViewEnumerator<TView> Chunks<TView>()
        where TView : IArchetypeChunkView<TView>, allows ref struct
        => ClientEntityContext.ScopedViews<TView>(_api, _scope);
#endif

    /// <summary>The query walked by entity, which a foreach takes: see <see cref="Entities"/>.</summary>
    public readonly struct EntityWalk
    {
        private readonly IEntityApi? _api;
        private readonly Scope _scope;

        internal EntityWalk(IEntityApi? api, Scope scope)
        {
            _api = api;
            _scope = scope;
        }

        public Enumerator GetEnumerator() => new(_api, _scope);
    }

    /// <exclude />
    [EditorBrowsable(EditorBrowsableState.Never)]
    public struct Enumerator : IDisposable
    {
        private readonly IEntityApi? _api;
        private readonly EntityBuffer? _buffer;
        private int _index;

        internal Enumerator(IEntityApi? api, Scope scope)
        {
            // Nothing to look in, or no scope to look at: either way this matches nothing, so a
            // property can hand one out when there is no current scope.
            if (api is null || scope.Handle.RawEntity.Id == 0)
            {
                _api = null;
                _buffer = null;
                _index = -1;
                return;
            }

            _buffer = api.CollectInScope(scope.Handle.RawEntity, Components);

            _api = api;
            _index = -1;
        }

        public readonly (T1, T2) Current
        {
            get
            {
                var handle = new EntityHandle(_buffer![_index], _api!);

                return (
                    new T1 { Handle = handle },
                    new T2 { Handle = handle });
            }
        }

        /// <summary>
        /// The next entity still alive: the ids were collected when the loop started, so one deleted since, by the
        /// body or by anything else, is skipped. Every shape of a tuple is the same entity, so one check covers them.
        /// </summary>
        public bool MoveNext()
        {
            if (_buffer is null)
                return false;

            while (++_index < _buffer.Count)
                if (_api!.IsAlive(_buffer[_index]))
                    return true;

            return false;
        }

        public readonly void Dispose()
        {
            _buffer?.Return();
        }
    }
}

/// <summary>
/// Every entity a scope holds that carries all 3 shapes. A plain foreach walks by view when the shapes are known.
/// <see cref="Entities"/> walks by entity.
/// </summary>
public readonly struct ScopedQuery<T1, T2, T3>
    where T1 : struct, IArchetypeQueryable
    where T2 : struct, IArchetypeMixin
    where T3 : struct, IArchetypeMixin
{
    private readonly ClientEntityContext? _api;
    private readonly Scope _scope;

    // Combined once per instantiation: Combine allocates, and a query must not.
    private static readonly ComponentSet Components = ComponentSet.Combine(default(T1).Components, default(T2).Components, default(T3).Components);

    internal ScopedQuery(ClientEntityContext? api, Scope scope)
    {
        _api = api;
        _scope = scope;
    }

    /// <summary>
    /// Walks the query by entity: the loop variable is a tuple of the shapes, which outlives the loop. The ids are collected when
    /// the loop starts and the loop opens no query scope, so its body may create and delete entities: one created
    /// in it is not visited, and one deleted before the walk reaches it is skipped.
    /// </summary>
    public EntityWalk Entities() => new(_api?.Api, _scope);

#if NET
    [EditorBrowsable(EditorBrowsableState.Never)]
    public ScopedViewEnumerator<TView> Chunks<TView>()
        where TView : IArchetypeChunkView<TView>, allows ref struct
        => ClientEntityContext.ScopedViews<TView>(_api, _scope);
#endif

    /// <summary>The query walked by entity, which a foreach takes: see <see cref="Entities"/>.</summary>
    public readonly struct EntityWalk
    {
        private readonly IEntityApi? _api;
        private readonly Scope _scope;

        internal EntityWalk(IEntityApi? api, Scope scope)
        {
            _api = api;
            _scope = scope;
        }

        public Enumerator GetEnumerator() => new(_api, _scope);
    }

    /// <exclude />
    [EditorBrowsable(EditorBrowsableState.Never)]
    public struct Enumerator : IDisposable
    {
        private readonly IEntityApi? _api;
        private readonly EntityBuffer? _buffer;
        private int _index;

        internal Enumerator(IEntityApi? api, Scope scope)
        {
            // Nothing to look in, or no scope to look at: either way this matches nothing, so a
            // property can hand one out when there is no current scope.
            if (api is null || scope.Handle.RawEntity.Id == 0)
            {
                _api = null;
                _buffer = null;
                _index = -1;
                return;
            }

            _buffer = api.CollectInScope(scope.Handle.RawEntity, Components);

            _api = api;
            _index = -1;
        }

        public readonly (T1, T2, T3) Current
        {
            get
            {
                var handle = new EntityHandle(_buffer![_index], _api!);

                return (
                    new T1 { Handle = handle },
                    new T2 { Handle = handle },
                    new T3 { Handle = handle });
            }
        }

        /// <summary>
        /// The next entity still alive: the ids were collected when the loop started, so one deleted since, by the
        /// body or by anything else, is skipped. Every shape of a tuple is the same entity, so one check covers them.
        /// </summary>
        public bool MoveNext()
        {
            if (_buffer is null)
                return false;

            while (++_index < _buffer.Count)
                if (_api!.IsAlive(_buffer[_index]))
                    return true;

            return false;
        }

        public readonly void Dispose()
        {
            _buffer?.Return();
        }
    }
}

/// <summary>
/// Every entity a scope holds that carries all 4 shapes. A plain foreach walks by view when the shapes are known.
/// <see cref="Entities"/> walks by entity.
/// </summary>
public readonly struct ScopedQuery<T1, T2, T3, T4>
    where T1 : struct, IArchetypeQueryable
    where T2 : struct, IArchetypeMixin
    where T3 : struct, IArchetypeMixin
    where T4 : struct, IArchetypeMixin
{
    private readonly ClientEntityContext? _api;
    private readonly Scope _scope;

    // Combined once per instantiation: Combine allocates, and a query must not.
    private static readonly ComponentSet Components = ComponentSet.Combine(default(T1).Components, default(T2).Components, default(T3).Components, default(T4).Components);

    internal ScopedQuery(ClientEntityContext? api, Scope scope)
    {
        _api = api;
        _scope = scope;
    }

    /// <summary>
    /// Walks the query by entity: the loop variable is a tuple of the shapes, which outlives the loop. The ids are collected when
    /// the loop starts and the loop opens no query scope, so its body may create and delete entities: one created
    /// in it is not visited, and one deleted before the walk reaches it is skipped.
    /// </summary>
    public EntityWalk Entities() => new(_api?.Api, _scope);

#if NET
    [EditorBrowsable(EditorBrowsableState.Never)]
    public ScopedViewEnumerator<TView> Chunks<TView>()
        where TView : IArchetypeChunkView<TView>, allows ref struct
        => ClientEntityContext.ScopedViews<TView>(_api, _scope);
#endif

    /// <summary>The query walked by entity, which a foreach takes: see <see cref="Entities"/>.</summary>
    public readonly struct EntityWalk
    {
        private readonly IEntityApi? _api;
        private readonly Scope _scope;

        internal EntityWalk(IEntityApi? api, Scope scope)
        {
            _api = api;
            _scope = scope;
        }

        public Enumerator GetEnumerator() => new(_api, _scope);
    }

    /// <exclude />
    [EditorBrowsable(EditorBrowsableState.Never)]
    public struct Enumerator : IDisposable
    {
        private readonly IEntityApi? _api;
        private readonly EntityBuffer? _buffer;
        private int _index;

        internal Enumerator(IEntityApi? api, Scope scope)
        {
            // Nothing to look in, or no scope to look at: either way this matches nothing, so a
            // property can hand one out when there is no current scope.
            if (api is null || scope.Handle.RawEntity.Id == 0)
            {
                _api = null;
                _buffer = null;
                _index = -1;
                return;
            }

            _buffer = api.CollectInScope(scope.Handle.RawEntity, Components);

            _api = api;
            _index = -1;
        }

        public readonly (T1, T2, T3, T4) Current
        {
            get
            {
                var handle = new EntityHandle(_buffer![_index], _api!);

                return (
                    new T1 { Handle = handle },
                    new T2 { Handle = handle },
                    new T3 { Handle = handle },
                    new T4 { Handle = handle });
            }
        }

        /// <summary>
        /// The next entity still alive: the ids were collected when the loop started, so one deleted since, by the
        /// body or by anything else, is skipped. Every shape of a tuple is the same entity, so one check covers them.
        /// </summary>
        public bool MoveNext()
        {
            if (_buffer is null)
                return false;

            while (++_index < _buffer.Count)
                if (_api!.IsAlive(_buffer[_index]))
                    return true;

            return false;
        }

        public readonly void Dispose()
        {
            _buffer?.Return();
        }
    }
}

/// <summary>
/// Every entity a scope holds that carries all 5 shapes. A plain foreach walks by view when the shapes are known.
/// <see cref="Entities"/> walks by entity.
/// </summary>
public readonly struct ScopedQuery<T1, T2, T3, T4, T5>
    where T1 : struct, IArchetypeQueryable
    where T2 : struct, IArchetypeMixin
    where T3 : struct, IArchetypeMixin
    where T4 : struct, IArchetypeMixin
    where T5 : struct, IArchetypeMixin
{
    private readonly ClientEntityContext? _api;
    private readonly Scope _scope;

    // Combined once per instantiation: Combine allocates, and a query must not.
    private static readonly ComponentSet Components = ComponentSet.Combine(default(T1).Components, default(T2).Components, default(T3).Components, default(T4).Components, default(T5).Components);

    internal ScopedQuery(ClientEntityContext? api, Scope scope)
    {
        _api = api;
        _scope = scope;
    }

    /// <summary>
    /// Walks the query by entity: the loop variable is a tuple of the shapes, which outlives the loop. The ids are collected when
    /// the loop starts and the loop opens no query scope, so its body may create and delete entities: one created
    /// in it is not visited, and one deleted before the walk reaches it is skipped.
    /// </summary>
    public EntityWalk Entities() => new(_api?.Api, _scope);

#if NET
    [EditorBrowsable(EditorBrowsableState.Never)]
    public ScopedViewEnumerator<TView> Chunks<TView>()
        where TView : IArchetypeChunkView<TView>, allows ref struct
        => ClientEntityContext.ScopedViews<TView>(_api, _scope);
#endif

    /// <summary>The query walked by entity, which a foreach takes: see <see cref="Entities"/>.</summary>
    public readonly struct EntityWalk
    {
        private readonly IEntityApi? _api;
        private readonly Scope _scope;

        internal EntityWalk(IEntityApi? api, Scope scope)
        {
            _api = api;
            _scope = scope;
        }

        public Enumerator GetEnumerator() => new(_api, _scope);
    }

    /// <exclude />
    [EditorBrowsable(EditorBrowsableState.Never)]
    public struct Enumerator : IDisposable
    {
        private readonly IEntityApi? _api;
        private readonly EntityBuffer? _buffer;
        private int _index;

        internal Enumerator(IEntityApi? api, Scope scope)
        {
            // Nothing to look in, or no scope to look at: either way this matches nothing, so a
            // property can hand one out when there is no current scope.
            if (api is null || scope.Handle.RawEntity.Id == 0)
            {
                _api = null;
                _buffer = null;
                _index = -1;
                return;
            }

            _buffer = api.CollectInScope(scope.Handle.RawEntity, Components);

            _api = api;
            _index = -1;
        }

        public readonly (T1, T2, T3, T4, T5) Current
        {
            get
            {
                var handle = new EntityHandle(_buffer![_index], _api!);

                return (
                    new T1 { Handle = handle },
                    new T2 { Handle = handle },
                    new T3 { Handle = handle },
                    new T4 { Handle = handle },
                    new T5 { Handle = handle });
            }
        }

        /// <summary>
        /// The next entity still alive: the ids were collected when the loop started, so one deleted since, by the
        /// body or by anything else, is skipped. Every shape of a tuple is the same entity, so one check covers them.
        /// </summary>
        public bool MoveNext()
        {
            if (_buffer is null)
                return false;

            while (++_index < _buffer.Count)
                if (_api!.IsAlive(_buffer[_index]))
                    return true;

            return false;
        }

        public readonly void Dispose()
        {
            _buffer?.Return();
        }
    }
}

/// <summary>
/// Every entity a scope holds that carries all 6 shapes. A plain foreach walks by view when the shapes are known.
/// <see cref="Entities"/> walks by entity.
/// </summary>
public readonly struct ScopedQuery<T1, T2, T3, T4, T5, T6>
    where T1 : struct, IArchetypeQueryable
    where T2 : struct, IArchetypeMixin
    where T3 : struct, IArchetypeMixin
    where T4 : struct, IArchetypeMixin
    where T5 : struct, IArchetypeMixin
    where T6 : struct, IArchetypeMixin
{
    private readonly ClientEntityContext? _api;
    private readonly Scope _scope;

    // Combined once per instantiation: Combine allocates, and a query must not.
    private static readonly ComponentSet Components = ComponentSet.Combine(default(T1).Components, default(T2).Components, default(T3).Components, default(T4).Components, default(T5).Components, default(T6).Components);

    internal ScopedQuery(ClientEntityContext? api, Scope scope)
    {
        _api = api;
        _scope = scope;
    }

    /// <summary>
    /// Walks the query by entity: the loop variable is a tuple of the shapes, which outlives the loop. The ids are collected when
    /// the loop starts and the loop opens no query scope, so its body may create and delete entities: one created
    /// in it is not visited, and one deleted before the walk reaches it is skipped.
    /// </summary>
    public EntityWalk Entities() => new(_api?.Api, _scope);

#if NET
    [EditorBrowsable(EditorBrowsableState.Never)]
    public ScopedViewEnumerator<TView> Chunks<TView>()
        where TView : IArchetypeChunkView<TView>, allows ref struct
        => ClientEntityContext.ScopedViews<TView>(_api, _scope);
#endif

    /// <summary>The query walked by entity, which a foreach takes: see <see cref="Entities"/>.</summary>
    public readonly struct EntityWalk
    {
        private readonly IEntityApi? _api;
        private readonly Scope _scope;

        internal EntityWalk(IEntityApi? api, Scope scope)
        {
            _api = api;
            _scope = scope;
        }

        public Enumerator GetEnumerator() => new(_api, _scope);
    }

    /// <exclude />
    [EditorBrowsable(EditorBrowsableState.Never)]
    public struct Enumerator : IDisposable
    {
        private readonly IEntityApi? _api;
        private readonly EntityBuffer? _buffer;
        private int _index;

        internal Enumerator(IEntityApi? api, Scope scope)
        {
            // Nothing to look in, or no scope to look at: either way this matches nothing, so a
            // property can hand one out when there is no current scope.
            if (api is null || scope.Handle.RawEntity.Id == 0)
            {
                _api = null;
                _buffer = null;
                _index = -1;
                return;
            }

            _buffer = api.CollectInScope(scope.Handle.RawEntity, Components);

            _api = api;
            _index = -1;
        }

        public readonly (T1, T2, T3, T4, T5, T6) Current
        {
            get
            {
                var handle = new EntityHandle(_buffer![_index], _api!);

                return (
                    new T1 { Handle = handle },
                    new T2 { Handle = handle },
                    new T3 { Handle = handle },
                    new T4 { Handle = handle },
                    new T5 { Handle = handle },
                    new T6 { Handle = handle });
            }
        }

        /// <summary>
        /// The next entity still alive: the ids were collected when the loop started, so one deleted since, by the
        /// body or by anything else, is skipped. Every shape of a tuple is the same entity, so one check covers them.
        /// </summary>
        public bool MoveNext()
        {
            if (_buffer is null)
                return false;

            while (++_index < _buffer.Count)
                if (_api!.IsAlive(_buffer[_index]))
                    return true;

            return false;
        }

        public readonly void Dispose()
        {
            _buffer?.Return();
        }
    }
}
