using System.ComponentModel;
using Friflo.Engine.ECS;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Entities;
#if NET
using ReadyM.SDK.Chunks;
#endif

namespace ReadyM.SDK.Client.Entities;

/// <summary>
/// Every entity of a shape, walked one of two ways. A plain foreach walks it by view: the loop variable is the
/// shape's view, through the <c>GetEnumerator</c> generated for the shape on this side. <see cref="Entities"/>
/// walks it by entity: the loop variable is the shape. A plain foreach never yields the shape, and where no walk by
/// view is there (a query over a type parameter, a netstandard2.0 client, which has no views) it does not compile.
/// </summary>
public readonly struct EntityQuery<T>
    where T : struct, IArchetypeQueryable
{
    private readonly ClientEntityContext? _context;

    private static ComponentTypes Components => ClientComponents.Resolve(default(T).Components);

    internal EntityQuery(ClientEntityContext context) => _context = context;

    /// <summary>
    /// Walks the query by entity: the loop variable is the shape, which outlives the loop. The ids are collected when
    /// the loop starts and the loop opens no query scope, so its body may create and delete entities: one created
    /// in it is not visited, and one deleted before the walk reaches it is skipped.
    /// </summary>
    public EntityWalk Entities() => new(_context);

    /// <summary>Narrows the query to the entities one scope holds.</summary>
    public ScopedQuery<T> InScope(Scope scope) => new(_context, scope);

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

        public readonly T Current => new() { Handle = new EntityHandle(_buffer![_index], _api!) };

        /// <summary>
        /// The next entity still alive: the ids were collected when the loop started, so one deleted since, by the
        /// body or by anything else, is skipped.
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