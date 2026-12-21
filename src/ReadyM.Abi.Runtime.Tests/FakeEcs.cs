using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ReadyM.Abi.Server;

namespace ReadyM.Abi.Runtime.Tests;

/// <summary>
/// The host's ECS for runtime tests, with no world behind it: chunks of components in native memory, handed out as the
/// relay hands out an archetype's columns. A test reads the same memory to see what a mod wrote.
/// </summary>
internal sealed unsafe class FakeEcs : IEcs, IDisposable
{
    // As the relay's ChunkComponent: the column's address, a mod-owned heap's handle, the stride
    [StructLayout(LayoutKind.Sequential)]
    private struct Column
    {
        public nint Data;
        public nint HeapSelf;
        public int Stride;
    }

    private sealed record Chunk(int ComponentId, nint Data, int Stride, nint Entities, int Count);

    private readonly Dictionary<string, int> _ids = [];
    private readonly List<Chunk> _chunks = [];
    private readonly HashSet<long> _dead = [];
    private int _nextEntity = 100;

    /// <summary>Hands every column out with no address, as the relay does for a component a mod owns.</summary>
    public bool ModOwned { get; set; }

    /// <summary>How many queries ran, to tell one host call per query from one per entity.</summary>
    public int Queries { get; private set; }

    /// <summary>One archetype holding only this component, one entity per value. Returns the column's address.</summary>
    public T* Add<T>(string typeFullName, params T[] values) where T : unmanaged
    {
        if (!_ids.TryGetValue(typeFullName, out var id))
            _ids[typeFullName] = id = _ids.Count + 1;

        var data = (T*)NativeMemory.AllocZeroed((nuint)values.Length, (nuint)sizeof(T));
        var entities = (long*)NativeMemory.AllocZeroed((nuint)values.Length, sizeof(long));
        for (var i = 0; i < values.Length; i++)
        {
            data[i] = values[i];
            entities[i] = Identity(_nextEntity++, revision: 1);
        }

        _chunks.Add(new Chunk(id, (nint)data, sizeof(T), (nint)entities, values.Length));
        return data;
    }

    /// <summary>An identity's bits as Friflo's RawEntity lays them out: the id, then the revision.</summary>
    public static long Identity(int id, short revision) => (uint)id | ((long)(ushort)revision << 32);

    public long EntityAt(int chunk, int row) => ((long*)_chunks[chunk].Entities)[row];

    public void Kill(long entity) => _dead.Add(entity);

    public int ComponentId(string typeFullName) => _ids.GetValueOrDefault(typeFullName, -1);

    public void Query(long componentIds, int count, Action<long, int, long> chunk)
    {
        Queries++;
        try
        {
            // Every fake archetype holds one component, so only a query for one matches
            if (count != 1)
                return;

            foreach (var held in _chunks.Where(c => c.ComponentId == *(int*)componentIds))
            {
                var column = new Column { Data = ModOwned ? 0 : held.Data, HeapSelf = ModOwned ? 1 : 0, Stride = held.Stride };
                chunk(held.Entities, held.Count, (long)(&column));
            }
        }
        finally
        {
            if (SdkHostCallback.TryGet(chunk, out var callback))
                callback.Release();
        }
    }

    public long Locate(long entity, int componentId)
    {
        if (_dead.Contains(entity))
            return 0;

        foreach (var held in _chunks.Where(c => c.ComponentId == componentId))
        {
            for (var row = 0; row < held.Count; row++)
            {
                if (((long*)held.Entities)[row] == entity)
                    return held.Data + row * held.Stride;
            }
        }

        return 0;
    }

    public bool IsAlive(long entity) => !_dead.Contains(entity) && _chunks.Any(c => new ReadOnlySpan<long>((void*)c.Entities, c.Count).Contains(entity));

    public void Dispose()
    {
        foreach (var chunk in _chunks)
        {
            NativeMemory.Free((void*)chunk.Data);
            NativeMemory.Free((void*)chunk.Entities);
        }

        _chunks.Clear();
    }
}
