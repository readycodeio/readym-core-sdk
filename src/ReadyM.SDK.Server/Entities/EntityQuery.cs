using System.ComponentModel;
using ReadyM.Api.Idents;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Chunks;
using ReadyM.SDK.Entities;

namespace ReadyM.SDK.Server.Entities;

/// <summary>
/// Every entity of a shape. How it is walked is decided for you: a shape whose components are all
/// known at compile time is walked by chunk, and anything else by identity. The choice is made by
/// overload resolution, so this type has no GetEnumerator of its own and a foreach binds one of the
/// extensions instead.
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

    [EditorBrowsable(EditorBrowsableState.Never)]
    public IdentityEnumerator Identities() => new(_api, Components);

    /// <summary>Narrows the query to the entities one scope holds.</summary>
    public ScopedQuery<T> InScope(Scope scope) => new(_api, scope);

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

            // Collected before the scope opens, so a failure here cannot leave one open.
            _buffer = api.CollectMatching(components);

            api.EnterQuery();

            _api = api;
            _index = -1;
        }

        public readonly T Current => new() { Handle = new EntityHandle(_buffer![_index], _api!) };

        public bool MoveNext() => _buffer is not null && ++_index < _buffer.Count;

        public readonly void Dispose()
        {
            if (_buffer is null)
                return;

            _buffer.Return();
            _api!.LeaveQuery();
        }
    }
}
