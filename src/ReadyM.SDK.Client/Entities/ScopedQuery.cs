using System.ComponentModel;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Entities;
#if NET
using ReadyM.SDK.Chunks;
#endif

namespace ReadyM.SDK.Client.Entities;

/// <summary>
/// Every entity a scope holds that carries the shape. A plain foreach walks by view when the shape is known.
/// <see cref="Entities"/> walks by entity.
/// </summary>
public readonly struct ScopedQuery<T> where T : struct, IArchetypeQueryable
{
    private readonly ClientEntityContext? _api;
    private readonly Scope _scope;

    internal ScopedQuery(ClientEntityContext? api, Scope scope)
    {
        _api = api;
        _scope = scope;
    }

    /// <summary>
    /// Walks the query by entity: the loop variable is the shape, which outlives the loop. The ids are collected when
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

            _buffer = api.CollectInScope(scope.Handle.RawEntity, default(T).Components);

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