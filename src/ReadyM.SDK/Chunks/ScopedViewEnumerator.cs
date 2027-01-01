using System.ComponentModel;
using ReadyM.SDK.Entities;

namespace ReadyM.SDK.Chunks;

/// <summary>Walks a scope's scattered entities by view, binding the components of one entity at a time.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public ref struct ScopedViewEnumerator<TView>
    where TView : IArchetypeChunkView<TView>, allows ref struct
{
    private readonly IEntityApi? _api;
    private readonly EntityBuffer? _buffer;
    private int _index;

    internal ScopedViewEnumerator(IEntityApi api, EntityBuffer buffer)
    {
        _api = api;
        _buffer = buffer;
        _index = -1;
        // Collection must succeed before opening the same structural guard as a chunk walk.
        api.EnterQuery();
    }

    public readonly TView Current
    {
        get
        {
            ref readonly var entity = ref _buffer!.At(_index);
            return TView.BindEntity(in entity, new EntityHandle(entity, _api));
        }
    }

    public bool MoveNext()
    {
        if (_buffer is null)
            return false;

        while (++_index < _buffer.Count)
            if (_api!.IsAlive(_buffer[_index]))
                return true;

        return false;
    }

    public void Dispose()
    {
        if (_buffer is null)
            return;

        var api = _api!;
        _buffer.Return();
        this = default;
        api.LeaveQuery();
    }
}
