using System.ComponentModel;
using ReadyM.Api.Idents;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Chunks;
using ReadyM.SDK.Entities;

namespace ReadyM.SDK.Server.Entities;

/// <summary>Every entity carrying all 2 shapes, without an archetype that names them.</summary>
public readonly ref struct EntityQuery<T1, T2>
    where T1 : struct, IArchetypeQueryable
    where T2 : struct, IArchetypeMixin
{
    private readonly ModServerEntityApi? _api;

    // Combined once per instantiation: Combine allocates, and a query must not.
    private static readonly ComponentSet Components = ComponentSet.Combine(default(T1).Components, default(T2).Components);

    internal EntityQuery(ModServerEntityApi api) => _api = api;

    /// <summary>
    /// Narrows the query to one dimension: its area and cell scopes and what they hold, not the shared entities.
    /// Without it a query sees every dimension.
    /// </summary>
    public ScopedQuery<T1, T2> InDimension(DimensionId dimension) => new(_api, dimension);

    [EditorBrowsable(EditorBrowsableState.Never)]
    public ChunkQuery<TView>.Enumerator Chunks<TView>()
        where TView : IArchetypeChunkView<TView>, allows ref struct
        => new ChunkQuery<TView>(_api).GetEnumerator();

    /// <summary>
    /// Walks the query by entity: the loop variable is a tuple of the shapes, which outlives the loop. The ids are collected when
    /// the loop starts and the loop opens no query scope, so its body may create and delete entities: one created
    /// in it is not visited, and one deleted before the walk reaches it is skipped.
    /// </summary>
    public EntityWalk Entities() => new(_api);

    /// <summary>Narrows the query to the entities one scope holds.</summary>
    public ScopedQuery<T1, T2> InScope(Scope scope) => new(_api, scope);

    /// <summary>The query walked by entity, which a foreach takes: see <see cref="Entities"/>.</summary>
    public readonly struct EntityWalk
    {
        private readonly ModServerEntityApi? _api;

        internal EntityWalk(ModServerEntityApi? api)
        {
            _api = api;
        }

        public IdentityEnumerator GetEnumerator() => new(_api, Components);
    }

    [EditorBrowsable(EditorBrowsableState.Never)]
    public struct IdentityEnumerator : IDisposable
    {
        private readonly ModServerEntityApi? _api;
        private readonly EntityBuffer? _buffer;
        private int _index;

        internal IdentityEnumerator(ModServerEntityApi? api, ComponentSet components)
        {
            // A query nobody gave a world to matches nothing, so a property can hand one out
            // when there is nothing to look in.
            if (api is null)
            {
                _api = null;
                _buffer = null;
                _index = -1;
                return;
            }

            _buffer = api.CollectMatching(components);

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

/// <summary>Every entity carrying all 3 shapes, without an archetype that names them.</summary>
public readonly ref struct EntityQuery<T1, T2, T3>
    where T1 : struct, IArchetypeQueryable
    where T2 : struct, IArchetypeMixin
    where T3 : struct, IArchetypeMixin
{
    private readonly ModServerEntityApi? _api;

    // Combined once per instantiation: Combine allocates, and a query must not.
    private static readonly ComponentSet Components = ComponentSet.Combine(default(T1).Components, default(T2).Components, default(T3).Components);

    internal EntityQuery(ModServerEntityApi api) => _api = api;

    /// <summary>
    /// Narrows the query to one dimension: its area and cell scopes and what they hold, not the shared entities.
    /// Without it a query sees every dimension.
    /// </summary>
    public ScopedQuery<T1, T2, T3> InDimension(DimensionId dimension) => new(_api, dimension);

    [EditorBrowsable(EditorBrowsableState.Never)]
    public ChunkQuery<TView>.Enumerator Chunks<TView>()
        where TView : IArchetypeChunkView<TView>, allows ref struct
        => new ChunkQuery<TView>(_api).GetEnumerator();

    /// <summary>
    /// Walks the query by entity: the loop variable is a tuple of the shapes, which outlives the loop. The ids are collected when
    /// the loop starts and the loop opens no query scope, so its body may create and delete entities: one created
    /// in it is not visited, and one deleted before the walk reaches it is skipped.
    /// </summary>
    public EntityWalk Entities() => new(_api);

    /// <summary>Narrows the query to the entities one scope holds.</summary>
    public ScopedQuery<T1, T2, T3> InScope(Scope scope) => new(_api, scope);

    /// <summary>The query walked by entity, which a foreach takes: see <see cref="Entities"/>.</summary>
    public readonly struct EntityWalk
    {
        private readonly ModServerEntityApi? _api;

        internal EntityWalk(ModServerEntityApi? api)
        {
            _api = api;
        }

        public IdentityEnumerator GetEnumerator() => new(_api, Components);
    }

    [EditorBrowsable(EditorBrowsableState.Never)]
    public struct IdentityEnumerator : IDisposable
    {
        private readonly ModServerEntityApi? _api;
        private readonly EntityBuffer? _buffer;
        private int _index;

        internal IdentityEnumerator(ModServerEntityApi? api, ComponentSet components)
        {
            // A query nobody gave a world to matches nothing, so a property can hand one out
            // when there is nothing to look in.
            if (api is null)
            {
                _api = null;
                _buffer = null;
                _index = -1;
                return;
            }

            _buffer = api.CollectMatching(components);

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

/// <summary>Every entity carrying all 4 shapes, without an archetype that names them.</summary>
public readonly ref struct EntityQuery<T1, T2, T3, T4>
    where T1 : struct, IArchetypeQueryable
    where T2 : struct, IArchetypeMixin
    where T3 : struct, IArchetypeMixin
    where T4 : struct, IArchetypeMixin
{
    private readonly ModServerEntityApi? _api;

    // Combined once per instantiation: Combine allocates, and a query must not.
    private static readonly ComponentSet Components = ComponentSet.Combine(default(T1).Components, default(T2).Components, default(T3).Components, default(T4).Components);

    internal EntityQuery(ModServerEntityApi api) => _api = api;

    /// <summary>
    /// Narrows the query to one dimension: its area and cell scopes and what they hold, not the shared entities.
    /// Without it a query sees every dimension.
    /// </summary>
    public ScopedQuery<T1, T2, T3, T4> InDimension(DimensionId dimension) => new(_api, dimension);

    [EditorBrowsable(EditorBrowsableState.Never)]
    public ChunkQuery<TView>.Enumerator Chunks<TView>()
        where TView : IArchetypeChunkView<TView>, allows ref struct
        => new ChunkQuery<TView>(_api).GetEnumerator();

    /// <summary>
    /// Walks the query by entity: the loop variable is a tuple of the shapes, which outlives the loop. The ids are collected when
    /// the loop starts and the loop opens no query scope, so its body may create and delete entities: one created
    /// in it is not visited, and one deleted before the walk reaches it is skipped.
    /// </summary>
    public EntityWalk Entities() => new(_api);

    /// <summary>Narrows the query to the entities one scope holds.</summary>
    public ScopedQuery<T1, T2, T3, T4> InScope(Scope scope) => new(_api, scope);

    /// <summary>The query walked by entity, which a foreach takes: see <see cref="Entities"/>.</summary>
    public readonly struct EntityWalk
    {
        private readonly ModServerEntityApi? _api;

        internal EntityWalk(ModServerEntityApi? api)
        {
            _api = api;
        }

        public IdentityEnumerator GetEnumerator() => new(_api, Components);
    }

    [EditorBrowsable(EditorBrowsableState.Never)]
    public struct IdentityEnumerator : IDisposable
    {
        private readonly ModServerEntityApi? _api;
        private readonly EntityBuffer? _buffer;
        private int _index;

        internal IdentityEnumerator(ModServerEntityApi? api, ComponentSet components)
        {
            // A query nobody gave a world to matches nothing, so a property can hand one out
            // when there is nothing to look in.
            if (api is null)
            {
                _api = null;
                _buffer = null;
                _index = -1;
                return;
            }

            _buffer = api.CollectMatching(components);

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

/// <summary>Every entity carrying all 5 shapes, without an archetype that names them.</summary>
public readonly ref struct EntityQuery<T1, T2, T3, T4, T5>
    where T1 : struct, IArchetypeQueryable
    where T2 : struct, IArchetypeMixin
    where T3 : struct, IArchetypeMixin
    where T4 : struct, IArchetypeMixin
    where T5 : struct, IArchetypeMixin
{
    private readonly ModServerEntityApi? _api;

    // Combined once per instantiation: Combine allocates, and a query must not.
    private static readonly ComponentSet Components = ComponentSet.Combine(default(T1).Components, default(T2).Components, default(T3).Components, default(T4).Components, default(T5).Components);

    internal EntityQuery(ModServerEntityApi api) => _api = api;

    /// <summary>
    /// Narrows the query to one dimension: its area and cell scopes and what they hold, not the shared entities.
    /// Without it a query sees every dimension.
    /// </summary>
    public ScopedQuery<T1, T2, T3, T4, T5> InDimension(DimensionId dimension) => new(_api, dimension);

    [EditorBrowsable(EditorBrowsableState.Never)]
    public ChunkQuery<TView>.Enumerator Chunks<TView>()
        where TView : IArchetypeChunkView<TView>, allows ref struct
        => new ChunkQuery<TView>(_api).GetEnumerator();

    /// <summary>
    /// Walks the query by entity: the loop variable is a tuple of the shapes, which outlives the loop. The ids are collected when
    /// the loop starts and the loop opens no query scope, so its body may create and delete entities: one created
    /// in it is not visited, and one deleted before the walk reaches it is skipped.
    /// </summary>
    public EntityWalk Entities() => new(_api);

    /// <summary>Narrows the query to the entities one scope holds.</summary>
    public ScopedQuery<T1, T2, T3, T4, T5> InScope(Scope scope) => new(_api, scope);

    /// <summary>The query walked by entity, which a foreach takes: see <see cref="Entities"/>.</summary>
    public readonly struct EntityWalk
    {
        private readonly ModServerEntityApi? _api;

        internal EntityWalk(ModServerEntityApi? api)
        {
            _api = api;
        }

        public IdentityEnumerator GetEnumerator() => new(_api, Components);
    }

    [EditorBrowsable(EditorBrowsableState.Never)]
    public struct IdentityEnumerator : IDisposable
    {
        private readonly ModServerEntityApi? _api;
        private readonly EntityBuffer? _buffer;
        private int _index;

        internal IdentityEnumerator(ModServerEntityApi? api, ComponentSet components)
        {
            // A query nobody gave a world to matches nothing, so a property can hand one out
            // when there is nothing to look in.
            if (api is null)
            {
                _api = null;
                _buffer = null;
                _index = -1;
                return;
            }

            _buffer = api.CollectMatching(components);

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

/// <summary>Every entity carrying all 6 shapes, without an archetype that names them.</summary>
public readonly ref struct EntityQuery<T1, T2, T3, T4, T5, T6>
    where T1 : struct, IArchetypeQueryable
    where T2 : struct, IArchetypeMixin
    where T3 : struct, IArchetypeMixin
    where T4 : struct, IArchetypeMixin
    where T5 : struct, IArchetypeMixin
    where T6 : struct, IArchetypeMixin
{
    private readonly ModServerEntityApi? _api;

    // Combined once per instantiation: Combine allocates, and a query must not.
    private static readonly ComponentSet Components = ComponentSet.Combine(default(T1).Components, default(T2).Components, default(T3).Components, default(T4).Components, default(T5).Components, default(T6).Components);

    internal EntityQuery(ModServerEntityApi api) => _api = api;

    /// <summary>
    /// Narrows the query to one dimension: its area and cell scopes and what they hold, not the shared entities.
    /// Without it a query sees every dimension.
    /// </summary>
    public ScopedQuery<T1, T2, T3, T4, T5, T6> InDimension(DimensionId dimension) => new(_api, dimension);

    [EditorBrowsable(EditorBrowsableState.Never)]
    public ChunkQuery<TView>.Enumerator Chunks<TView>()
        where TView : IArchetypeChunkView<TView>, allows ref struct
        => new ChunkQuery<TView>(_api).GetEnumerator();

    /// <summary>
    /// Walks the query by entity: the loop variable is a tuple of the shapes, which outlives the loop. The ids are collected when
    /// the loop starts and the loop opens no query scope, so its body may create and delete entities: one created
    /// in it is not visited, and one deleted before the walk reaches it is skipped.
    /// </summary>
    public EntityWalk Entities() => new(_api);

    /// <summary>Narrows the query to the entities one scope holds.</summary>
    public ScopedQuery<T1, T2, T3, T4, T5, T6> InScope(Scope scope) => new(_api, scope);

    /// <summary>The query walked by entity, which a foreach takes: see <see cref="Entities"/>.</summary>
    public readonly struct EntityWalk
    {
        private readonly ModServerEntityApi? _api;

        internal EntityWalk(ModServerEntityApi? api)
        {
            _api = api;
        }

        public IdentityEnumerator GetEnumerator() => new(_api, Components);
    }

    [EditorBrowsable(EditorBrowsableState.Never)]
    public struct IdentityEnumerator : IDisposable
    {
        private readonly ModServerEntityApi? _api;
        private readonly EntityBuffer? _buffer;
        private int _index;

        internal IdentityEnumerator(ModServerEntityApi? api, ComponentSet components)
        {
            // A query nobody gave a world to matches nothing, so a property can hand one out
            // when there is nothing to look in.
            if (api is null)
            {
                _api = null;
                _buffer = null;
                _index = -1;
                return;
            }

            _buffer = api.CollectMatching(components);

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
