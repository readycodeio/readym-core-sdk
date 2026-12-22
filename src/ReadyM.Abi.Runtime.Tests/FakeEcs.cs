using System.Runtime.InteropServices;
using ReadyM.Abi.LuaContracts;
using ReadyM.Abi.Server;

namespace ReadyM.Abi.Runtime.Tests;

/// <summary>
/// The host's ECS for runtime tests, with no world behind it: archetypes of components in native memory, handed out as
/// the relay hands out an archetype's columns, and the relay's entity rules in small: a delete waits while a query is
/// open, a create is refused then, and an entity asked to be deleted reads as gone. A test reads the same memory to see
/// what a mod wrote.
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

    // One archetype: its components' ids, each one's column and stride, and its entities. Its first component is what
    // names it: a shape's own, whose id is also the shape's
    private sealed class Chunk(int[] ids, nint[] data, int[] strides, nint entities, int capacity)
    {
        public int Id => ids[0];
        public int[] Ids => ids;
        public nint[] Data => data;
        public int[] Strides => strides;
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
    private readonly Dictionary<string, (IReadOnlyList<ShapeField> Fields, SchemaTypes Types)> _declared = [];
    private readonly Dictionary<(int Component, int Offset, long Key), long> _indexed = [];
    private readonly List<(int Id, int Component, bool Created, Action<long> Handler)> _handlers = [];
    private readonly List<long> _created = [];
    private int _nextEntity = 100;
    private int _nextSubscription;

    /// <summary>Hands every column out with no address, as the relay does for a component a mod owns.</summary>
    public bool ModOwned { get; set; }

    /// <summary>How many queries ran, to tell one host call per query from one per entity.</summary>
    public int Queries { get; private set; }

    /// <summary>How many queries are open: begun and not yet ended.</summary>
    public int OpenQueries { get; private set; }

    /// <summary>How often a component was asked for by entity: what a walk by identity does for each, and a walk by chunk never.</summary>
    public int Locates { get; private set; }

    /// <summary>Every rule-bearing call, in order, for a test that checks when a delete was applied.</summary>
    public List<string> Calls { get; } = [];

    /// <summary>One archetype holding only this component, one entity per value. Returns the column's address.</summary>
    public T* Add<T>(string typeFullName, params T[] values) where T : unmanaged
    {
        var chunk = NewChunk([typeFullName], [sizeof(T)], Math.Max(values.Length, 1));
        var data = (T*)chunk.Data[0];
        for (var i = 0; i < values.Length; i++)
        {
            data[i] = values[i];
            ((long*)chunk.Entities)[i] = Identity(_nextEntity++, revision: 1);
        }

        chunk.Count = values.Length;
        return data;
    }

    /// <summary>An empty archetype of one component, with room for entities a mod creates. Returns the shape's id and its column.</summary>
    public (int Shape, nint Data) DeclareShape(string name, int stride, int capacity = 64)
    {
        var chunk = NewChunk([name], [stride], capacity);
        return (chunk.Id, chunk.Data[0]);
    }

    /// <summary>
    /// An empty archetype for a shape as its schema describes it: its own component and one per mixin it includes. The
    /// host then answers for each component's fields, as the relay does. Returns the shape's id and its own column.
    /// </summary>
    public (int Shape, nint Data) DeclareShape(ShapeSchema shape, SchemaTypes types, int capacity = 64)
    {
        // What it shows, and the mixins other mods added to it, which it holds without showing
        var components = ShapeLayout.ComponentsOf(shape, types).Select(c => (c.Component, c.Fields)).ToList();
        components.AddRange(ShapeLayout.HeldBy(shape, types).Where(held => components.All(c => c.Component != held)).Select(held => (held, types.Mixin(held)!.Fields)));
        foreach (var (component, fields) in components)
            _declared[component] = (fields, types);

        var chunk = NewChunk([.. components.Select(c => c.Component)], [.. components.Select(c => ShapeLayout.Of(c.Fields, types, out _, out _))], capacity);
        return (chunk.Id, chunk.Data[0]);
    }

    /// <summary>The column of one component of a declared shape's archetype.</summary>
    public nint ColumnOf(string shape, string component)
    {
        var chunk = _chunks.First(c => c.Id == _ids[shape]);
        return chunk.Data[Array.IndexOf(chunk.Ids, _ids[component])];
    }

    // A bridged component's times, asked for by its name and "#times": the component given for it, or itself when none is
    private readonly Dictionary<string, string> _timesOf = [];

    /// <summary>Says which component holds a component's times, as a networked component of the SDK before has one.</summary>
    public void TimesOf(string component, string times) => _timesOf[component] = times;

    private string Named(string component) =>
        component.EndsWith("#times", StringComparison.Ordinal) ? _timesOf.GetValueOrDefault(component[..^6], component[..^6]) : component;

    public int ShapeSize(string component) => _declared.TryGetValue(Named(component), out var found) ? ShapeLayout.Of(found.Fields, found.Types, out _, out _) : -1;

    // Every string of a fake shape is the identifier of text the host keeps
    public int StringForm(string component, string field) => 0;

    public int FieldOffset(string component, string field)
    {
        if (!_declared.TryGetValue(component, out var found))
            return -1;

        // A part of a struct by its path. This host has no type of its own to store a bridged struct in, so it lays
        // one out by the rule, as it does everything
        var fields = found.Fields;
        var offset = 0;
        var parts = field.Split('.');
        for (var at = 0; at < parts.Length; at++)
        {
            ShapeLayout.Of(fields, found.Types, out var offsets, out _);
            var index = fields.Select((f, i) => f.Name == parts[at] ? i : -1).DefaultIfEmpty(-1).Max();
            if (index < 0)
                return -1;

            offset += offsets[index];
            if (at + 1 < parts.Length)
            {
                if (found.Types.Struct(fields[index].Type) is not { } inside)
                    return -1;

                fields = inside.Fields;
            }
        }

        return offset;
    }

    public long FieldType(string component, string field)
    {
        if (!_declared.TryGetValue(component, out var found))
            return 0;

        var parts = field.Split('.');
        var declared = found.Fields.FirstOrDefault(f => f.Name == parts[0]);
        foreach (var part in parts.Skip(1))
            declared = found.Types.Struct(declared?.Type)?.Fields.FirstOrDefault(f => f.Name == part);

        return declared is null ? 0 : ShapeLayout.TypeHash(declared, found.Types);
    }

    private Chunk NewChunk(string[] names, int[] strides, int capacity)
    {
        var ids = new int[names.Length];
        var data = new nint[names.Length];
        for (var i = 0; i < names.Length; i++)
        {
            if (!_ids.TryGetValue(names[i], out ids[i]))
                _ids[names[i]] = ids[i] = _ids.Count + 1;
            data[i] = (nint)NativeMemory.AllocZeroed((nuint)capacity, (nuint)strides[i]);
        }

        var chunk = new Chunk(ids, data, strides, (nint)NativeMemory.AllocZeroed((nuint)capacity, sizeof(long)), capacity);
        _chunks.Add(chunk);
        return chunk;
    }

    /// <summary>An identity's bits as Friflo's RawEntity lays them out: the id, then the revision.</summary>
    public static long Identity(int id, short revision) => (uint)id | ((long)(ushort)revision << 32);

    public long EntityAt(int chunk, int row) => ((long*)_chunks[chunk].Entities)[row];

    public int CountOf(string name) => _chunks.Where(c => c.Id == _ids[name]).Sum(c => c.Count);

    public void Kill(long entity) => _dead.Add(entity);

    public int ComponentId(string typeFullName) => _ids.GetValueOrDefault(Named(typeFullName), -1);

    public int ShapeId(string name) => _ids.GetValueOrDefault(name, -1);

    public void Query(long componentIds, int count, Action<long, int, long> chunk)
    {
        Queries++;
        try
        {
            var wanted = new ReadOnlySpan<int>((int*)componentIds, count).ToArray();
            var columns = stackalloc Column[Math.Max(count, 1)];

            // Every archetype holding all the components asked for, its columns in the order they were asked in
            foreach (var held in _chunks.Where(c => c.Count > 0 && wanted.All(id => c.Ids.Contains(id))))
            {
                for (var i = 0; i < count; i++)
                {
                    var at = Array.IndexOf(held.Ids, wanted[i]);
                    columns[i] = new Column { Data = ModOwned ? 0 : held.Data[at], HeapSelf = ModOwned ? 1 : 0, Stride = held.Strides[at] };
                }

                chunk(held.Entities, held.Count, (long)columns);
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
        Locates++;
        if (_dead.Contains(entity) || !Find(entity, out var chunk, out var row))
            return 0;

        var at = Array.IndexOf(chunk.Ids, componentId);
        return at < 0 ? 0 : chunk.Data[at] + row * chunk.Strides[at];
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
        for (var i = 0; i < chunk.Ids.Length; i++)
            new Span<byte>((void*)(chunk.Data[i] + row * chunk.Strides[i]), chunk.Strides[i]).Clear();
        var entity = Identity(_nextEntity++, revision: 1);
        ((long*)chunk.Entities)[row] = entity;
        Calls.Add($"create {shape}");
        _created.Add(entity);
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

    // --- The host's indexes and handlers, in small ------------------------------------------------------------------

    public void WriteIndexed(long entity, int componentId, int offset, long key)
    {
        var address = Locate(entity, componentId);
        if (address == 0)
            throw new InvalidOperationException("The entity is gone, or does not hold that component.");

        var (name, declared) = _declared.First(d => _ids[d.Key] == componentId);
        ShapeLayout.Of(declared.Fields, declared.Types, out var offsets, out _);
        var field = declared.Fields[Array.IndexOf(offsets, offset)];
        if (!field.Indexed)
            throw new ArgumentException("No indexed field is there.");
        if (key != 0 && _indexed.TryGetValue((componentId, offset, key), out var holder) && holder != entity)
            throw new InvalidOperationException($"Another entity holds this value of {name}.{field.Name} already: an indexed value names one entity.");

        foreach (var old in _indexed.Where(i => i.Value == entity && i.Key.Component == componentId && i.Key.Offset == offset).Select(i => i.Key).ToList())
            _indexed.Remove(old);
        if (key != 0)
            _indexed[(componentId, offset, key)] = entity;

        switch (ShapeLayout.SizeOf(field, declared.Types, out _))
        {
            case 1: *(byte*)(address + offset) = (byte)key; break;
            case 2: *(short*)(address + offset) = (short)key; break;
            case 4: *(int*)(address + offset) = (int)key; break;
            default: *(long*)(address + offset) = key; break;
        }
    }

    public long Find(int componentId, int offset, long key) => _indexed.GetValueOrDefault((componentId, offset, key));

    public int OnCreated(int componentId, Action<long> handler) => On(componentId, true, handler);

    public int OnDeleted(int componentId, Action<long> handler) => On(componentId, false, handler);

    private int On(int componentId, bool created, Action<long> handler)
    {
        _handlers.Add((++_nextSubscription, componentId, created, handler));
        return _nextSubscription;
    }

    public void OffEntity(int subscription)
    {
        if (_handlers.RemoveAll(h => h.Id == subscription) == 0)
            throw new ArgumentException($"No subscription {subscription}: it was ended already, or never made");
    }

    /// <summary>What the relay does when a mod returns to it: every create since is told to its handlers.</summary>
    public void TellCreated()
    {
        while (_created.Count > 0)
        {
            var due = _created.ToArray();
            _created.Clear();
            foreach (var entity in due)
                Tell(entity, created: true);
        }
    }

    private void Tell(long entity, bool created)
    {
        foreach (var handler in _handlers.Where(h => h.Created == created).ToArray())
        {
            if (Find(entity, out var chunk, out _) && chunk.Ids.Contains(handler.Component))
                handler.Handler(entity);
        }
    }

    // --- Write recipes -----------------------------------------------------------------------------------------------

    private readonly Dictionary<(string Component, string Field), nint> _recipes = [];
    private uint* _clock = (uint*)NativeMemory.AllocZeroed(sizeof(uint));

    /// <summary>The host's current network time, which a write copies to a field's time.</summary>
    public uint Clock
    {
        get => *_clock;
        set => *_clock = value;
    }

    /// <summary>Gives a field a recipe, as the relay gives one to a field it can have written in place. Returns its address.</summary>
    public nint AllowWrite(string component, string field, RmWriteRecipe recipe)
    {
        recipe.Clock = (long)_clock;
        var made = (RmWriteRecipe*)NativeMemory.Alloc((nuint)sizeof(RmWriteRecipe));
        *made = recipe;
        _recipes[(component, field)] = (nint)made;
        return (nint)made;
    }

    /// <summary>How many writes went through the host, which a write in place never does.</summary>
    public int HostWrites { get; private set; }

    public long WriteRecipe(string component, string field) => _recipes.GetValueOrDefault((component, field));

    public void Write(long entity, int componentId, long recipe, long value)
    {
        HostWrites++;
        var made = (RmWriteRecipe*)recipe;
        var row = Locate(entity, componentId);
        if (row == 0)
            throw new InvalidOperationException("The entity is gone, or does not hold that component.");

        RmWriteRecipe.Apply(made, (byte*)row, made->TimeComponent >= 0 ? (byte*)Locate(entity, made->TimeComponent) : null, (byte*)value);
    }

    // The game's own structure: the fake has none
    public void QueryInScope(long scope, long componentIds, int count, Action<long, int> entities) => throw new NotSupportedException("The fake host has no scopes.");
    public void QueryInDimension(int dimension, long componentIds, int count, Action<long, int> entities) => throw new NotSupportedException("The fake host has no dimensions.");
    public long ScopeOf(long entity) => 0;
    public void MakeResident(long entity) => throw new InvalidOperationException("The entity is not in a cell, or is a resident already.");
    public void EndResidency(long entity) => throw new InvalidOperationException("The entity is not a resident, or its cell is not in memory.");
    public bool IsResident(long entity) => false;

    // As the ECS: the last entity moves into the gap, in every column
    private void Remove(long entity)
    {
        if (!Find(entity, out var chunk, out var row))
            return;

        Tell(entity, created: false);
        _created.Remove(entity);
        foreach (var held in _indexed.Where(i => i.Value == entity).Select(i => i.Key).ToList())
            _indexed.Remove(held);

        var last = --chunk.Count;
        if (row != last)
        {
            for (var i = 0; i < chunk.Ids.Length; i++)
                Buffer.MemoryCopy((void*)(chunk.Data[i] + last * chunk.Strides[i]), (void*)(chunk.Data[i] + row * chunk.Strides[i]), chunk.Strides[i], chunk.Strides[i]);
            ((long*)chunk.Entities)[row] = ((long*)chunk.Entities)[last];
        }

        Calls.Add("delete applied");
    }

    public void Dispose()
    {
        foreach (var chunk in _chunks)
        {
            foreach (var column in chunk.Data)
                NativeMemory.Free((void*)column);
            NativeMemory.Free((void*)chunk.Entities);
        }

        _chunks.Clear();
        foreach (var recipe in _recipes.Values)
            NativeMemory.Free((void*)recipe);
        _recipes.Clear();
        NativeMemory.Free(_clock);
        _clock = null;
    }
}
