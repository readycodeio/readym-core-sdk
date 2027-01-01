using ReadyM.Api.Idents;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Chunks;

namespace ReadyM.SDK.Server.Entities;

/// <summary>
/// Every entity a scope holds that carries all 2 shapes. A plain foreach walks by view when the shapes are known.
/// <see cref="Entities"/> walks by entity.
/// </summary>
public readonly ref struct ScopedQuery<T1, T2>
    where T1 : struct, IArchetypeQueryable
    where T2 : struct, IArchetypeMixin
{
    private readonly ModServerEntityApi? _api;
    private readonly Scope _scope;
    private readonly DimensionId? _dimension;

    // Combined once per instantiation: Combine allocates, and a query must not.
    private static readonly ComponentSet Components = ComponentSet.Combine(default(T1).Components, default(T2).Components);

    internal ScopedQuery(ModServerEntityApi? api, Scope scope)
    {
        _api = api;
        _scope = scope;
    }

    internal ScopedQuery(ModServerEntityApi? api, DimensionId dimension)
    {
        _api = api;
        _dimension = dimension;
    }

    /// <summary>
    /// Walks the query by entity: the loop variable is a tuple of the shapes, which outlives the loop. The ids are collected when
    /// the loop starts and the loop opens no query scope, so its body may create and delete entities: one created
    /// in it is not visited, and one deleted before the walk reaches it is skipped.
    /// </summary>
    public EntityWalk Entities() => new(_api, _scope, _dimension);

    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    public ScopedViewEnumerator<TView> Chunks<TView>()
        where TView : IArchetypeChunkView<TView>, allows ref struct
        => ModServerEntityApi.ScopedViews<TView>(_api, _scope, _dimension);

    /// <summary>The query walked by entity, which a foreach takes: see <see cref="Entities"/>.</summary>
    public readonly struct EntityWalk
    {
        private readonly ModServerEntityApi? _api;
        private readonly Scope _scope;
        private readonly DimensionId? _dimension;

        internal EntityWalk(ModServerEntityApi? api, Scope scope, DimensionId? dimension)
        {
            _api = api;
            _scope = scope;
            _dimension = dimension;
        }

        public Enumerator GetEnumerator() => new(_api, _scope, _dimension);
    }

    /// <exclude />
    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    public struct Enumerator : IDisposable
    {
        private readonly IEntityApi? _api;
        private readonly EntityBuffer? _buffer;
        private int _index;

        internal Enumerator(ModServerEntityApi? api, Scope scope, DimensionId? dimension)
        {
            // Nothing to look in, or no scope to look at: either way this matches nothing, so a
            // property can hand one out when there is no current scope.
            if (api is null || dimension is null && scope.Handle.RawEntity.Id == 0)
            {
                _api = null;
                _buffer = null;
                _index = -1;
                return;
            }

            _buffer = api.CollectScoped(scope, dimension, Components);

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
public readonly ref struct ScopedQuery<T1, T2, T3>
    where T1 : struct, IArchetypeQueryable
    where T2 : struct, IArchetypeMixin
    where T3 : struct, IArchetypeMixin
{
    private readonly ModServerEntityApi? _api;
    private readonly Scope _scope;
    private readonly DimensionId? _dimension;

    // Combined once per instantiation: Combine allocates, and a query must not.
    private static readonly ComponentSet Components = ComponentSet.Combine(default(T1).Components, default(T2).Components, default(T3).Components);

    internal ScopedQuery(ModServerEntityApi? api, Scope scope)
    {
        _api = api;
        _scope = scope;
    }

    internal ScopedQuery(ModServerEntityApi? api, DimensionId dimension)
    {
        _api = api;
        _dimension = dimension;
    }

    /// <summary>
    /// Walks the query by entity: the loop variable is a tuple of the shapes, which outlives the loop. The ids are collected when
    /// the loop starts and the loop opens no query scope, so its body may create and delete entities: one created
    /// in it is not visited, and one deleted before the walk reaches it is skipped.
    /// </summary>
    public EntityWalk Entities() => new(_api, _scope, _dimension);

    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    public ScopedViewEnumerator<TView> Chunks<TView>()
        where TView : IArchetypeChunkView<TView>, allows ref struct
        => ModServerEntityApi.ScopedViews<TView>(_api, _scope, _dimension);

    /// <summary>The query walked by entity, which a foreach takes: see <see cref="Entities"/>.</summary>
    public readonly struct EntityWalk
    {
        private readonly ModServerEntityApi? _api;
        private readonly Scope _scope;
        private readonly DimensionId? _dimension;

        internal EntityWalk(ModServerEntityApi? api, Scope scope, DimensionId? dimension)
        {
            _api = api;
            _scope = scope;
            _dimension = dimension;
        }

        public Enumerator GetEnumerator() => new(_api, _scope, _dimension);
    }

    /// <exclude />
    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    public struct Enumerator : IDisposable
    {
        private readonly IEntityApi? _api;
        private readonly EntityBuffer? _buffer;
        private int _index;

        internal Enumerator(ModServerEntityApi? api, Scope scope, DimensionId? dimension)
        {
            // Nothing to look in, or no scope to look at: either way this matches nothing, so a
            // property can hand one out when there is no current scope.
            if (api is null || dimension is null && scope.Handle.RawEntity.Id == 0)
            {
                _api = null;
                _buffer = null;
                _index = -1;
                return;
            }

            _buffer = api.CollectScoped(scope, dimension, Components);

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
public readonly ref struct ScopedQuery<T1, T2, T3, T4>
    where T1 : struct, IArchetypeQueryable
    where T2 : struct, IArchetypeMixin
    where T3 : struct, IArchetypeMixin
    where T4 : struct, IArchetypeMixin
{
    private readonly ModServerEntityApi? _api;
    private readonly Scope _scope;
    private readonly DimensionId? _dimension;

    // Combined once per instantiation: Combine allocates, and a query must not.
    private static readonly ComponentSet Components = ComponentSet.Combine(default(T1).Components, default(T2).Components, default(T3).Components, default(T4).Components);

    internal ScopedQuery(ModServerEntityApi? api, Scope scope)
    {
        _api = api;
        _scope = scope;
    }

    internal ScopedQuery(ModServerEntityApi? api, DimensionId dimension)
    {
        _api = api;
        _dimension = dimension;
    }

    /// <summary>
    /// Walks the query by entity: the loop variable is a tuple of the shapes, which outlives the loop. The ids are collected when
    /// the loop starts and the loop opens no query scope, so its body may create and delete entities: one created
    /// in it is not visited, and one deleted before the walk reaches it is skipped.
    /// </summary>
    public EntityWalk Entities() => new(_api, _scope, _dimension);

    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    public ScopedViewEnumerator<TView> Chunks<TView>()
        where TView : IArchetypeChunkView<TView>, allows ref struct
        => ModServerEntityApi.ScopedViews<TView>(_api, _scope, _dimension);

    /// <summary>The query walked by entity, which a foreach takes: see <see cref="Entities"/>.</summary>
    public readonly struct EntityWalk
    {
        private readonly ModServerEntityApi? _api;
        private readonly Scope _scope;
        private readonly DimensionId? _dimension;

        internal EntityWalk(ModServerEntityApi? api, Scope scope, DimensionId? dimension)
        {
            _api = api;
            _scope = scope;
            _dimension = dimension;
        }

        public Enumerator GetEnumerator() => new(_api, _scope, _dimension);
    }

    /// <exclude />
    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    public struct Enumerator : IDisposable
    {
        private readonly IEntityApi? _api;
        private readonly EntityBuffer? _buffer;
        private int _index;

        internal Enumerator(ModServerEntityApi? api, Scope scope, DimensionId? dimension)
        {
            // Nothing to look in, or no scope to look at: either way this matches nothing, so a
            // property can hand one out when there is no current scope.
            if (api is null || dimension is null && scope.Handle.RawEntity.Id == 0)
            {
                _api = null;
                _buffer = null;
                _index = -1;
                return;
            }

            _buffer = api.CollectScoped(scope, dimension, Components);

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
public readonly ref struct ScopedQuery<T1, T2, T3, T4, T5>
    where T1 : struct, IArchetypeQueryable
    where T2 : struct, IArchetypeMixin
    where T3 : struct, IArchetypeMixin
    where T4 : struct, IArchetypeMixin
    where T5 : struct, IArchetypeMixin
{
    private readonly ModServerEntityApi? _api;
    private readonly Scope _scope;
    private readonly DimensionId? _dimension;

    // Combined once per instantiation: Combine allocates, and a query must not.
    private static readonly ComponentSet Components = ComponentSet.Combine(default(T1).Components, default(T2).Components, default(T3).Components, default(T4).Components, default(T5).Components);

    internal ScopedQuery(ModServerEntityApi? api, Scope scope)
    {
        _api = api;
        _scope = scope;
    }

    internal ScopedQuery(ModServerEntityApi? api, DimensionId dimension)
    {
        _api = api;
        _dimension = dimension;
    }

    /// <summary>
    /// Walks the query by entity: the loop variable is a tuple of the shapes, which outlives the loop. The ids are collected when
    /// the loop starts and the loop opens no query scope, so its body may create and delete entities: one created
    /// in it is not visited, and one deleted before the walk reaches it is skipped.
    /// </summary>
    public EntityWalk Entities() => new(_api, _scope, _dimension);

    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    public ScopedViewEnumerator<TView> Chunks<TView>()
        where TView : IArchetypeChunkView<TView>, allows ref struct
        => ModServerEntityApi.ScopedViews<TView>(_api, _scope, _dimension);

    /// <summary>The query walked by entity, which a foreach takes: see <see cref="Entities"/>.</summary>
    public readonly struct EntityWalk
    {
        private readonly ModServerEntityApi? _api;
        private readonly Scope _scope;
        private readonly DimensionId? _dimension;

        internal EntityWalk(ModServerEntityApi? api, Scope scope, DimensionId? dimension)
        {
            _api = api;
            _scope = scope;
            _dimension = dimension;
        }

        public Enumerator GetEnumerator() => new(_api, _scope, _dimension);
    }

    /// <exclude />
    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    public struct Enumerator : IDisposable
    {
        private readonly IEntityApi? _api;
        private readonly EntityBuffer? _buffer;
        private int _index;

        internal Enumerator(ModServerEntityApi? api, Scope scope, DimensionId? dimension)
        {
            // Nothing to look in, or no scope to look at: either way this matches nothing, so a
            // property can hand one out when there is no current scope.
            if (api is null || dimension is null && scope.Handle.RawEntity.Id == 0)
            {
                _api = null;
                _buffer = null;
                _index = -1;
                return;
            }

            _buffer = api.CollectScoped(scope, dimension, Components);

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
public readonly ref struct ScopedQuery<T1, T2, T3, T4, T5, T6>
    where T1 : struct, IArchetypeQueryable
    where T2 : struct, IArchetypeMixin
    where T3 : struct, IArchetypeMixin
    where T4 : struct, IArchetypeMixin
    where T5 : struct, IArchetypeMixin
    where T6 : struct, IArchetypeMixin
{
    private readonly ModServerEntityApi? _api;
    private readonly Scope _scope;
    private readonly DimensionId? _dimension;

    // Combined once per instantiation: Combine allocates, and a query must not.
    private static readonly ComponentSet Components = ComponentSet.Combine(default(T1).Components, default(T2).Components, default(T3).Components, default(T4).Components, default(T5).Components, default(T6).Components);

    internal ScopedQuery(ModServerEntityApi? api, Scope scope)
    {
        _api = api;
        _scope = scope;
    }

    internal ScopedQuery(ModServerEntityApi? api, DimensionId dimension)
    {
        _api = api;
        _dimension = dimension;
    }

    /// <summary>
    /// Walks the query by entity: the loop variable is a tuple of the shapes, which outlives the loop. The ids are collected when
    /// the loop starts and the loop opens no query scope, so its body may create and delete entities: one created
    /// in it is not visited, and one deleted before the walk reaches it is skipped.
    /// </summary>
    public EntityWalk Entities() => new(_api, _scope, _dimension);

    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    public ScopedViewEnumerator<TView> Chunks<TView>()
        where TView : IArchetypeChunkView<TView>, allows ref struct
        => ModServerEntityApi.ScopedViews<TView>(_api, _scope, _dimension);

    /// <summary>The query walked by entity, which a foreach takes: see <see cref="Entities"/>.</summary>
    public readonly struct EntityWalk
    {
        private readonly ModServerEntityApi? _api;
        private readonly Scope _scope;
        private readonly DimensionId? _dimension;

        internal EntityWalk(ModServerEntityApi? api, Scope scope, DimensionId? dimension)
        {
            _api = api;
            _scope = scope;
            _dimension = dimension;
        }

        public Enumerator GetEnumerator() => new(_api, _scope, _dimension);
    }

    /// <exclude />
    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    public struct Enumerator : IDisposable
    {
        private readonly IEntityApi? _api;
        private readonly EntityBuffer? _buffer;
        private int _index;

        internal Enumerator(ModServerEntityApi? api, Scope scope, DimensionId? dimension)
        {
            // Nothing to look in, or no scope to look at: either way this matches nothing, so a
            // property can hand one out when there is no current scope.
            if (api is null || dimension is null && scope.Handle.RawEntity.Id == 0)
            {
                _api = null;
                _buffer = null;
                _index = -1;
                return;
            }

            _buffer = api.CollectScoped(scope, dimension, Components);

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
