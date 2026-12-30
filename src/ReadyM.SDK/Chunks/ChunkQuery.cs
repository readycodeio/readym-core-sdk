using ReadyM.SDK.Entities;

namespace ReadyM.SDK.Chunks;

/// <summary>A query that walks chunks rather than entity IDs.</summary>
public readonly ref struct ChunkQuery<TView>
    where TView : IArchetypeChunkView<TView>, allows ref struct
{
    private readonly IChunkSource? _source;

    internal ChunkQuery(IChunkSource? source) => _source = source;

    public Enumerator GetEnumerator() => new(_source);

    /// <exclude />
    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    public ref struct Enumerator
    {
        private readonly ChunkBuffer? _buffer;
        private readonly EntityHandle _prototype;

        private TView _chunk;
        private int _chunkIndex;
        private int _index;
        private int _count;

        private readonly IChunkSource? _source;

        internal Enumerator(IChunkSource? source)
        {
            // A query nobody gave a world to matches nothing, so a property can hand one out when
            // there is nothing to look in.
            if (source is null)
            {
                _source = null;
                _buffer = null;
                _chunk = default!;
                _chunkIndex = 0;
                _index = 0;
                _count = 0;
                return;
            }

            _source = source;
            _prototype = source.Prototype;
            var components = TView.Components;
            _buffer = source.Collect(components);
            if (components.SlotMap is { } map)
                _buffer.ExpandSlots(map);

            // Only once the chunks are collected: the enumerator is made before the loop's try, so a collect that
            // throws after the scope opened would leave it open, and every later create would be refused.
            source.EnterQuery();
            _chunk = default!;
            _chunkIndex = -1;
            _index = 0;
            _count = 0;
        }

        public readonly TView Current => _chunk.At(_index);

        /// <summary>Walks entities within a chunk, and binds the next chunk when one runs out.</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public bool MoveNext()
        {
            if (_buffer is null)
                return false;

            while (++_index >= _count)
            {
                if (++_chunkIndex >= _buffer.ChunkCount)
                    return false;

                _count = _buffer.CountOf(_chunkIndex);
                _chunk = TView.Bind(_buffer.SlotsOf(_chunkIndex), _buffer.EntitiesOf(_chunkIndex), _prototype);
                _index = -1;
            }

            return true;
        }

        public readonly void Dispose()
        {
            if (_buffer is null)
                return;

            _buffer.Return();
            _source!.LeaveQuery();
        }
    }
}