using System.ComponentModel;
using ReadyM.Api.Idents;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Chunks;
using ReadyM.SDK.Entities;

namespace ReadyM.SDK.Server.Entities;

/// <summary>
/// Every entity of a shape, walked one of two ways. A plain foreach walks it by view: the loop variable is the
/// shape's view, through the <c>GetEnumerator</c> generated for the shape on this side. <see cref="Entities"/>
/// walks it by entity: the loop variable is the shape. A plain foreach never yields the shape, and where no walk by
/// view is there (a query over a type parameter) it does not compile.
/// </summary>
public readonly ref struct EntityQuery<T>
    where T : struct, IArchetypeQueryable
{
    private readonly ModServerEntityApi? _api;

    private static ComponentSet Components => default(T).Components;

    internal EntityQuery(ModServerEntityApi api) => _api = api;

    /// <summary>
    /// Narrows the query to one dimension: its area and cell scopes and what they hold, not the shared entities.
    /// Without it a query sees every dimension.
    /// </summary>
    public ScopedQuery<T> InDimension(DimensionId dimension) => new(_api, dimension);

    [EditorBrowsable(EditorBrowsableState.Never)]
    public ChunkQuery<TView>.Enumerator Chunks<TView>()
        where TView : IArchetypeChunkView<TView>, allows ref struct
        => new ChunkQuery<TView>(_api).GetEnumerator();

    /// <summary>
    /// Walks the query by entity: the loop variable is the shape, which outlives the loop. The ids are collected when
    /// the loop starts and the loop opens no query scope, so its body may create and delete entities: one created
    /// in it is not visited, and one deleted before the walk reaches it is skipped.
    /// </summary>
    public EntityWalk Entities() => new(_api);

    /// <summary>Narrows the query to the entities one scope holds.</summary>
    public ScopedQuery<T> InScope(Scope scope) => new(_api, scope);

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
