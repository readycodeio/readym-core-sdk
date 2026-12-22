using System.Runtime.InteropServices;
using ReadyM.Abi.LuaContracts;
using ReadyM.Abi.Server;

namespace ReadyM.Abi.Runtime.Tests;

/// <summary>
/// The host's ECS for runtime tests, with no world behind it: chunks of components in native memory, handed out as the
/// relay hands out an archetype's columns, and the relay's entity rules in small: a delete waits while a query is open,
/// a create is refused then, and an entity asked to be deleted reads as gone. A test reads the same memory to see what
/// a mod wrote.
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

    // One archetype holding one component: its id is the component's and the shape's alike
    private sealed class Chunk(int id, nint data, int stride, nint entities, int capacity)
    {
        public int Id => id;
        public nint Data => data;
        public int Stride => stride;
        public nint Entities => entities;
        public int Capacity => capacity;
        public int Count;
    }

    private readonly Dictionary<string, int> _ids = [];
    private readonly List<Chunk> _chunks = [];
    private readonly HashSet<long> _dead = [];
    private readonly HashSet<long> _pending = [];
    private readonly Dictionary<string, int> _stringIds = new() { [""] = 0 };
    private readonly List<string> _strings = [""];
    private int _nextEntity = 100;

    /// <summary>Hands every column out with no address, as the relay does for a component a mod owns.</summary>
    public bool ModOwned { get; set; }

    /// <summary>How many queries ran, to tell one host call per query from one per entity.</summary>
    public int Queries { get; private set; }

    /// <summary>How many queries are open: begun and not yet ended.</summary>
    public int OpenQueries { get; private set; }

    /// <summary>Every rule-bearing call, in order, for a test that checks when a delete was applied.</summary>
    public List<string> Calls { get; } = [];

    /// <summary>One archetype holding only this component, one entity per value. Returns the column's address.</summary>
    public T* Add<T>(string typeFullName, params T[] values) where T : unmanaged
    {
        var chunk = NewChunk(typeFullName, sizeof(T), Math.Max(values.Length, 1));
        var data = (T*)chunk.Data;
        for (var i = 0; i < values.Length; i++)
        {
            data[i] = values[i];
            ((long*)chunk.Entities)[i] = Identity(_nextEntity++, revision: 1);
        }

        chunk.Count = values.Length;
        return data;
    }

    /// <summary>An empty archetype for a declared shape, with room for entities a mod creates. Returns the shape's id and its column.</summary>
    public (int Shape, nint Data) DeclareShape(string name, int stride, int capacity = 64)
    {
        var chunk = NewChunk(name, stride, capacity);
        return (chunk.Id, chunk.Data);
    }

    /// <summary>The same from a shape's schema, which the host then answers questions about, as the relay does.</summary>
    public (int Shape, nint Data) DeclareShape(ShapeSchema shape, SchemaTypes types, int capacity = 64)
    {
        _schemas[shape.Name] = (shape, types);
        return DeclareShape(shape.Name, ShapeLayout.Of(shape, types, out _), capacity);
    }

    private readonly Dictionary<string, (ShapeSchema Shape, SchemaTypes Types)> _schemas = [];

    public int ShapeSize(string name) => _schemas.TryGetValue(name, out var found) ? ShapeLayout.Of(found.Shape, found.Types, out _) : -1;

    public int FieldOffset(string shape, string field)
    {
        if (!_schemas.TryGetValue(shape, out var found))
            return -1;

        ShapeLayout.Of(found.Shape, found.Types, out var offsets);
        return found.Shape.Fields.Select((f, i) => f.Name == field ? offsets[i] : -1).DefaultIfEmpty(-1).Max();
    }

    public long FieldType(string shape, string field) =>
        _schemas.TryGetValue(shape, out var found) && found.Shape.Fields.FirstOrDefault(f => f.Name == field) is { } declared
            ? ShapeLayout.TypeHash(declared, found.Types) : 0;

    private Chunk NewChunk(string name, int stride, int capacity)
    {
        if (!_ids.TryGetValue(name, out var id))
            _ids[name] = id = _ids.Count + 1;

        var chunk = new Chunk(id, (nint)NativeMemory.AllocZeroed((nuint)capacity, (nuint)stride), stride, (nint)NativeMemory.AllocZeroed((nuint)capacity, sizeof(long)), capacity);
        _chunks.Add(chunk);
        return chunk;
    }

    /// <summary>An identity's bits as Friflo's RawEntity lays them out: the id, then the revision.</summary>
    public static long Identity(int id, short revision) => (uint)id | ((long)(ushort)revision << 32);

    public long EntityAt(int chunk, int row) => ((long*)_chunks[chunk].Entities)[row];

    public int CountOf(string name) => _chunks.Where(c => c.Id == _ids[name]).Sum(c => c.Count);

    public void Kill(long entity) => _dead.Add(entity);

    public int ComponentId(string typeFullName) => _ids.GetValueOrDefault(typeFullName, -1);

    public int ShapeId(string name) => _ids.GetValueOrDefault(name, -1);

    public void Query(long componentIds, int count, Action<long, int, long> chunk)
    {
        Queries++;
        try
        {
            // Every fake archetype holds one component, so only a query for one matches
            if (count != 1)
                return;

            foreach (var held in _chunks.Where(c => c.Id == *(int*)componentIds && c.Count > 0))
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

    /// <summary>How often a component was asked for by entity: what a walk by identity does for each, and a walk by chunk never.</summary>
    public int Locates { get; private set; }

    public long Locate(long entity, int componentId)
    {
        Locates++;
        if (_dead.Contains(entity))
            return 0;

        foreach (var held in _chunks.Where(c => c.Id == componentId))
        {
            for (var row = 0; row < held.Count; row++)
            {
                if (((long*)held.Entities)[row] == entity)
                    return held.Data + row * held.Stride;
            }
        }

        return 0;
    }

    public bool IsAlive(long entity) => !_dead.Contains(entity) && !_pending.Contains(entity) && Find(entity, out _, out _);

    public long Create(int shape)
    {
        if (OpenQueries > 0)
            throw new InvalidOperationException("An entity cannot be created while a query is open: create it after the loop.");

        var chunk = _chunks.First(c => c.Id == shape);
        if (chunk.Count == chunk.Capacity)
            throw new InvalidOperationException("The fake archetype is full");

        var row = chunk.Count++;
        new Span<byte>((void*)(chunk.Data + row * chunk.Stride), chunk.Stride).Clear();
        var entity = Identity(_nextEntity++, revision: 1);
        ((long*)chunk.Entities)[row] = entity;
        Calls.Add($"create {shape}");
        return entity;
    }

    public bool Delete(long entity)
    {
        if (_dead.Contains(entity) || !Find(entity, out _, out _))
            return false;

        if (OpenQueries > 0)
        {
            if (!_pending.Add(entity))
                return false;
            Calls.Add("delete deferred");
            return true;
        }

        Remove(entity);
        return true;
    }

    public void BeginQuery() => OpenQueries++;

    public void EndQuery()
    {
        if (OpenQueries == 0)
            throw new InvalidOperationException("No query of this mod is open.");
        if (--OpenQueries > 0)
            return;

        foreach (var entity in _pending.ToArray())
            Remove(entity);
        _pending.Clear();
    }

    public int Intern(string text)
    {
        if (!_stringIds.TryGetValue(text, out var id))
        {
            _stringIds[text] = id = _strings.Count;
            _strings.Add(text);
        }

        return id;
    }

    public string TextOf(int id) => _strings[id];

    private bool Find(long entity, out Chunk chunk, out int row)
    {
        foreach (var held in _chunks)
        {
            for (row = 0; row < held.Count; row++)
            {
                if (((long*)held.Entities)[row] == entity)
                {
                    chunk = held;
                    return true;
                }
            }
        }

        chunk = null!;
        row = -1;
        return false;
    }

    // As the ECS: the last entity moves into the gap
    private void Remove(long entity)
    {
        if (!Find(entity, out var chunk, out var row))
            return;

        var last = --chunk.Count;
        if (row != last)
        {
            Buffer.MemoryCopy((void*)(chunk.Data + last * chunk.Stride), (void*)(chunk.Data + row * chunk.Stride), chunk.Stride, chunk.Stride);
            ((long*)chunk.Entities)[row] = ((long*)chunk.Entities)[last];
        }

        Calls.Add("delete applied");
    }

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
