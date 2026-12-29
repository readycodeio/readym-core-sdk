using System.Collections;
using Neo.IronLua;

namespace ReadyM.SDK.Lua;

/// <summary>What a LuaList reads and writes, counted from 0 as C# does.</summary>
internal interface ILuaItems
{
    string Name { get; }

    int Count { get; }

    object? this[int index] { get; set; }

    void Add(object? item);

    void Insert(int index, object? item);

    void RemoveAt(int index);

    bool Contains(object? item);
}

/// <summary>
/// A list of C#'s in a script: it counts from 0, and is a view, so what is written to it is written to what it is of.
/// </summary>
internal sealed class LuaList(ILuaItems items) : LuaTable, ILuaEnumerable
{
    public ILuaItems Items => items;

    IEnumerator IEnumerable.GetEnumerator()
    {
        for (var i = 0; i < items.Count; i++)
            yield return LuaValues.ToLua(items[i]);
    }

    public override string ToString() => $"{items.Name}, a list of {items.Count}";

    protected override int OnLen() => items.Count;

    protected override object? OnIndex(object key) => key switch
    {
        string name => name switch
        {
            "Add" => new Action<object, object?>((_, item) => items.Add(item)),
            "Insert" => new Action<object, int, object?>((_, at, item) => items.Insert(Index(at, items.Count + 1), item)),
            "RemoveAt" => new Action<object, int>((_, at) => items.RemoveAt(Index(at, items.Count))),
            "Contains" => new Func<object, object?, bool>((_, item) => items.Contains(item)),
            _ => throw new MissingMemberException($"{items.Name} is a list, which has no {name}{LuaNames.Closest(name, ["Add", "Insert", "RemoveAt", "Contains"])}"),
        },
        // Past either end there is nothing, as in a table
        _ => At(key) is var at && at >= 0 && at < items.Count ? LuaValues.ToLua(items[(int)at]) : null,
    };

    protected override bool OnNewIndex(object key, object value)
    {
        if (key is string name)
            throw new InvalidOperationException($"{items.Name} is a list, so {name} cannot be set on it");

        items[Index(At(key), items.Count)] = value;
        return true;
    }

    private int Index(long at, int count) => at >= 0 && at < count
        ? (int)at
        : throw new ArgumentOutOfRangeException(null, $"{items.Name} has {items.Count} items, and {at} is not one of them");

    private long At(object key) => LuaValues.Unwrap(key) is double or float or int or long or byte or short or ushort or uint or sbyte && Convert.ToDouble(key) % 1 == 0
        ? Convert.ToInt64(key)
        : throw new ArgumentException($"{items.Name} is a list, which {LuaValues.Shown(key)} is no index of");
}

/// <summary>Any list C# has.</summary>
internal sealed class ListItems(IList list) : ILuaItems
{
    private readonly Type _item = list.GetType() is var type && type.IsArray
        ? type.GetElementType()!
        : type.GetInterfaces().FirstOrDefault(one => one.IsGenericType && one.GetGenericTypeDefinition() == typeof(IList<>))?.GetGenericArguments()[0] ?? typeof(object);

    public IList List => list;

    public string Name => $"This list of {_item.Name}";

    public int Count => list.Count;

    public object? this[int index]
    {
        get => list[index];
        set => list[index] = Converted(value);
    }

    public void Add(object? item) => list.Add(Converted(item));

    public void Insert(int index, object? item) => list.Insert(index, Converted(item));

    public void RemoveAt(int index) => list.RemoveAt(index);

    public bool Contains(object? item) => LuaValues.ToCSharp(item, _item, out var converted) is not null && list.Contains(converted);

    private object? Converted(object? value) => LuaValues.ToCSharp(value, _item, out var converted) is not null
        ? converted
        : throw new ArgumentException($"The list holds {_item.Name}, got {LuaValues.Shown(value)}");
}

/// <summary>A shape's list, by the methods the SDK writes for it: ItemsCount, GetItems, SetItems, AddItems and the rest.</summary>
internal sealed class ShapeItems(LuaMembers members, object shape, string name) : ILuaItems
{
    public string Name => $"{members.Type.Name}.{name}";

    public int Count => (int)members.Get(shape, name + "Count")!;

    public object? this[int index]
    {
        get => members.Call(shape, "Get" + name, [index]);
        set => members.Call(shape, "Set" + name, [index, value]);
    }

    public void Add(object? item) => members.Call(shape, "Add" + name, [item]);

    public void Insert(int index, object? item) => members.Call(shape, "Insert" + name, [index, item]);

    public void RemoveAt(int index) => members.Call(shape, "RemoveAt" + name, [index]);

    public bool Contains(object? item) => members.Call(shape, "Contains" + name, [item]) is true;
}

/// <summary>Generated dictionaries expose Contains and Get. Some existing shapes expose TryGet instead.</summary>
internal sealed class LuaDictionary(LuaMembers members, object shape, string name, bool tryGet) : LuaTable
{
    public override string ToString() => $"{members.Type.Name}.{name}, a dictionary of {OnLen()}";

    protected override int OnLen() => (int)members.Get(shape, name + "Count")!;

    protected override object? OnIndex(object key)
    {
        if (tryGet)
            return members.Call(shape, $"TryGet{name}Value", [key], readOutputs: true) is LuaResult { Values: [true, var value] } ? value : null;
        return members.Call(shape, $"Contains{name}Key", [key]) is true ? members.Call(shape, "Get" + name, [key]) : null;
    }

    // nil takes the key away, as in a table
    protected override bool OnNewIndex(object key, object? value)
    {
        if (value is null)
            members.Call(shape, "Remove" + name, [key]);
        else
            members.Call(shape, "Set" + name, [key, value]);
        return true;
    }
}
