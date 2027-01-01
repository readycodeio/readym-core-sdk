using ReadyM.Api.Idents;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Chunks;

namespace ReadyM.SDK.Server.Entities;

/// <summary>
/// Every entity a scope holds that carries the shape. A plain foreach walks by view when the shape is known.
/// <see cref="Entities"/> walks by entity.
/// </summary>
public readonly ref struct ScopedQuery<T> where T : struct, IArchetypeQueryable
{
    private readonly ModServerEntityApi? _api;
    private readonly Scope _scope;
    private readonly DimensionId? _dimension;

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
    /// Walks the query by entity: the loop variable is the shape, which outlives the loop. The ids are collected when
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

            _buffer = api.CollectScoped(scope, dimension, default(T).Components);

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
