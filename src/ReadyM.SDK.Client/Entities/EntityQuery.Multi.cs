using System.ComponentModel;
using Friflo.Engine.ECS;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Entities;
#if NET
using ReadyM.SDK.Chunks;
#endif

namespace ReadyM.SDK.Client.Entities;

/// <summary>Every entity carrying all 2 shapes, without an archetype that names them.</summary>
public readonly struct EntityQuery<T1, T2>
    where T1 : struct, IArchetypeQueryable
    where T2 : struct, IArchetypeMixin
{
    private readonly ClientEntityContext? _context;

    private static readonly ComponentTypes Components = new()
    {
        ClientComponents.Resolve(default(T1).Components),
        ClientComponents.Resolve(default(T2).Components)
    };

    internal EntityQuery(ClientEntityContext context) => _context = context;

    /// <summary>
    /// Walks the query by entity: the loop variable is a tuple of the shapes, which outlives the loop. The ids are collected when
    /// the loop starts and the loop opens no query scope, so its body may create and delete entities: one created
    /// in it is not visited, and one deleted before the walk reaches it is skipped.
    /// </summary>
    public EntityWalk Entities() => new(_context);

    /// <summary>Narrows the query to the entities one scope holds.</summary>
    public ScopedQuery<T1, T2> InScope(Scope scope) => new(_context, scope);

#if NET
    [EditorBrowsable(EditorBrowsableState.Never)]
    public ChunkQuery<TView>.Enumerator Chunks<TView>()
        where TView : IArchetypeChunkView<TView>, allows ref struct
        => new ChunkQuery<TView>(_context?.ChunkSource).GetEnumerator();
#endif

    /// <summary>The query walked by entity, which a foreach takes: see <see cref="Entities"/>.</summary>
    public readonly struct EntityWalk
    {
        private readonly ClientEntityContext? _context;

        internal EntityWalk(ClientEntityContext? context)
        {
            _context = context;
        }

        public IdentityEnumerator GetEnumerator() => new(_context, Components);
    }

    [EditorBrowsable(EditorBrowsableState.Never)]
    public struct IdentityEnumerator : IDisposable
    {
        private readonly IEntityApi? _api;
        private readonly EntityBuffer? _buffer;
        private int _index;

        internal IdentityEnumerator(ClientEntityContext? context, ComponentTypes components)
        {
            // A query nobody gave a world to matches nothing, so a property can hand one out
            // when there is nothing to look in.
            if (context is null)
            {
                _api = null;
                _buffer = null;
                _index = -1;
                return;
            }

            _buffer = EntityBuffer.Fill(context.Store.Query(new QueryFilter().AllComponents(components)));

            _api = context.Api;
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
public readonly struct EntityQuery<T1, T2, T3>
    where T1 : struct, IArchetypeQueryable
    where T2 : struct, IArchetypeMixin
    where T3 : struct, IArchetypeMixin
{
    private readonly ClientEntityContext? _context;

    private static readonly ComponentTypes Components = new()
    {
        ClientComponents.Resolve(default(T1).Components),
        ClientComponents.Resolve(default(T2).Components),
        ClientComponents.Resolve(default(T3).Components)
    };

    internal EntityQuery(ClientEntityContext context) => _context = context;

    /// <summary>
    /// Walks the query by entity: the loop variable is a tuple of the shapes, which outlives the loop. The ids are collected when
    /// the loop starts and the loop opens no query scope, so its body may create and delete entities: one created
    /// in it is not visited, and one deleted before the walk reaches it is skipped.
    /// </summary>
    public EntityWalk Entities() => new(_context);

    /// <summary>Narrows the query to the entities one scope holds.</summary>
    public ScopedQuery<T1, T2, T3> InScope(Scope scope) => new(_context, scope);

#if NET
    [EditorBrowsable(EditorBrowsableState.Never)]
    public ChunkQuery<TView>.Enumerator Chunks<TView>()
        where TView : IArchetypeChunkView<TView>, allows ref struct
        => new ChunkQuery<TView>(_context?.ChunkSource).GetEnumerator();
#endif

    /// <summary>The query walked by entity, which a foreach takes: see <see cref="Entities"/>.</summary>
    public readonly struct EntityWalk
    {
        private readonly ClientEntityContext? _context;

        internal EntityWalk(ClientEntityContext? context)
        {
            _context = context;
        }

        public IdentityEnumerator GetEnumerator() => new(_context, Components);
    }

    [EditorBrowsable(EditorBrowsableState.Never)]
    public struct IdentityEnumerator : IDisposable
    {
        private readonly IEntityApi? _api;
        private readonly EntityBuffer? _buffer;
        private int _index;

        internal IdentityEnumerator(ClientEntityContext? context, ComponentTypes components)
        {
            // A query nobody gave a world to matches nothing, so a property can hand one out
            // when there is nothing to look in.
            if (context is null)
            {
                _api = null;
                _buffer = null;
                _index = -1;
                return;
            }

            _buffer = EntityBuffer.Fill(context.Store.Query(new QueryFilter().AllComponents(components)));

            _api = context.Api;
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
public readonly struct EntityQuery<T1, T2, T3, T4>
    where T1 : struct, IArchetypeQueryable
    where T2 : struct, IArchetypeMixin
    where T3 : struct, IArchetypeMixin
    where T4 : struct, IArchetypeMixin
{
    private readonly ClientEntityContext? _context;

    private static readonly ComponentTypes Components = new()
    {
        ClientComponents.Resolve(default(T1).Components),
        ClientComponents.Resolve(default(T2).Components),
        ClientComponents.Resolve(default(T3).Components),
        ClientComponents.Resolve(default(T4).Components)
    };

    internal EntityQuery(ClientEntityContext context) => _context = context;

    /// <summary>
    /// Walks the query by entity: the loop variable is a tuple of the shapes, which outlives the loop. The ids are collected when
    /// the loop starts and the loop opens no query scope, so its body may create and delete entities: one created
    /// in it is not visited, and one deleted before the walk reaches it is skipped.
    /// </summary>
    public EntityWalk Entities() => new(_context);

    /// <summary>Narrows the query to the entities one scope holds.</summary>
    public ScopedQuery<T1, T2, T3, T4> InScope(Scope scope) => new(_context, scope);

#if NET
    [EditorBrowsable(EditorBrowsableState.Never)]
    public ChunkQuery<TView>.Enumerator Chunks<TView>()
        where TView : IArchetypeChunkView<TView>, allows ref struct
        => new ChunkQuery<TView>(_context?.ChunkSource).GetEnumerator();
#endif

    /// <summary>The query walked by entity, which a foreach takes: see <see cref="Entities"/>.</summary>
    public readonly struct EntityWalk
    {
        private readonly ClientEntityContext? _context;

        internal EntityWalk(ClientEntityContext? context)
        {
            _context = context;
        }

        public IdentityEnumerator GetEnumerator() => new(_context, Components);
    }

    [EditorBrowsable(EditorBrowsableState.Never)]
    public struct IdentityEnumerator : IDisposable
    {
        private readonly IEntityApi? _api;
        private readonly EntityBuffer? _buffer;
        private int _index;

        internal IdentityEnumerator(ClientEntityContext? context, ComponentTypes components)
        {
            // A query nobody gave a world to matches nothing, so a property can hand one out
            // when there is nothing to look in.
            if (context is null)
            {
                _api = null;
                _buffer = null;
                _index = -1;
                return;
            }

            _buffer = EntityBuffer.Fill(context.Store.Query(new QueryFilter().AllComponents(components)));

            _api = context.Api;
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
public readonly struct EntityQuery<T1, T2, T3, T4, T5>
    where T1 : struct, IArchetypeQueryable
    where T2 : struct, IArchetypeMixin
    where T3 : struct, IArchetypeMixin
    where T4 : struct, IArchetypeMixin
    where T5 : struct, IArchetypeMixin
{
    private readonly ClientEntityContext? _context;

    private static readonly ComponentTypes Components = new()
    {
        ClientComponents.Resolve(default(T1).Components),
        ClientComponents.Resolve(default(T2).Components),
        ClientComponents.Resolve(default(T3).Components),
        ClientComponents.Resolve(default(T4).Components),
        ClientComponents.Resolve(default(T5).Components)
    };

    internal EntityQuery(ClientEntityContext context) => _context = context;

    /// <summary>
    /// Walks the query by entity: the loop variable is a tuple of the shapes, which outlives the loop. The ids are collected when
    /// the loop starts and the loop opens no query scope, so its body may create and delete entities: one created
    /// in it is not visited, and one deleted before the walk reaches it is skipped.
    /// </summary>
    public EntityWalk Entities() => new(_context);

    /// <summary>Narrows the query to the entities one scope holds.</summary>
    public ScopedQuery<T1, T2, T3, T4, T5> InScope(Scope scope) => new(_context, scope);

#if NET
    [EditorBrowsable(EditorBrowsableState.Never)]
    public ChunkQuery<TView>.Enumerator Chunks<TView>()
        where TView : IArchetypeChunkView<TView>, allows ref struct
        => new ChunkQuery<TView>(_context?.ChunkSource).GetEnumerator();
#endif

    /// <summary>The query walked by entity, which a foreach takes: see <see cref="Entities"/>.</summary>
    public readonly struct EntityWalk
    {
        private readonly ClientEntityContext? _context;

        internal EntityWalk(ClientEntityContext? context)
        {
            _context = context;
        }

        public IdentityEnumerator GetEnumerator() => new(_context, Components);
    }

    [EditorBrowsable(EditorBrowsableState.Never)]
    public struct IdentityEnumerator : IDisposable
    {
        private readonly IEntityApi? _api;
        private readonly EntityBuffer? _buffer;
        private int _index;

        internal IdentityEnumerator(ClientEntityContext? context, ComponentTypes components)
        {
            // A query nobody gave a world to matches nothing, so a property can hand one out
            // when there is nothing to look in.
            if (context is null)
            {
                _api = null;
                _buffer = null;
                _index = -1;
                return;
            }

            _buffer = EntityBuffer.Fill(context.Store.Query(new QueryFilter().AllComponents(components)));

            _api = context.Api;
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
public readonly struct EntityQuery<T1, T2, T3, T4, T5, T6>
    where T1 : struct, IArchetypeQueryable
    where T2 : struct, IArchetypeMixin
    where T3 : struct, IArchetypeMixin
    where T4 : struct, IArchetypeMixin
    where T5 : struct, IArchetypeMixin
    where T6 : struct, IArchetypeMixin
{
    private readonly ClientEntityContext? _context;

    private static readonly ComponentTypes Components = new()
    {
        ClientComponents.Resolve(default(T1).Components),
        ClientComponents.Resolve(default(T2).Components),
        ClientComponents.Resolve(default(T3).Components),
        ClientComponents.Resolve(default(T4).Components),
        ClientComponents.Resolve(default(T5).Components),
        ClientComponents.Resolve(default(T6).Components)
    };

    internal EntityQuery(ClientEntityContext context) => _context = context;

    /// <summary>
    /// Walks the query by entity: the loop variable is a tuple of the shapes, which outlives the loop. The ids are collected when
    /// the loop starts and the loop opens no query scope, so its body may create and delete entities: one created
    /// in it is not visited, and one deleted before the walk reaches it is skipped.
    /// </summary>
    public EntityWalk Entities() => new(_context);

    /// <summary>Narrows the query to the entities one scope holds.</summary>
    public ScopedQuery<T1, T2, T3, T4, T5, T6> InScope(Scope scope) => new(_context, scope);

#if NET
    [EditorBrowsable(EditorBrowsableState.Never)]
    public ChunkQuery<TView>.Enumerator Chunks<TView>()
        where TView : IArchetypeChunkView<TView>, allows ref struct
        => new ChunkQuery<TView>(_context?.ChunkSource).GetEnumerator();
#endif

    /// <summary>The query walked by entity, which a foreach takes: see <see cref="Entities"/>.</summary>
    public readonly struct EntityWalk
    {
        private readonly ClientEntityContext? _context;

        internal EntityWalk(ClientEntityContext? context)
        {
            _context = context;
        }

        public IdentityEnumerator GetEnumerator() => new(_context, Components);
    }

    [EditorBrowsable(EditorBrowsableState.Never)]
    public struct IdentityEnumerator : IDisposable
    {
        private readonly IEntityApi? _api;
        private readonly EntityBuffer? _buffer;
        private int _index;

        internal IdentityEnumerator(ClientEntityContext? context, ComponentTypes components)
        {
            // A query nobody gave a world to matches nothing, so a property can hand one out
            // when there is nothing to look in.
            if (context is null)
            {
                _api = null;
                _buffer = null;
                _index = -1;
                return;
            }

            _buffer = EntityBuffer.Fill(context.Store.Query(new QueryFilter().AllComponents(components)));

            _api = context.Api;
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