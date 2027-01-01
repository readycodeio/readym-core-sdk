using System.Collections;
using System.Dynamic;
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
internal sealed class LuaList(ILuaItems items) : DynamicObject, ICollection
{
    public ILuaItems Items => items;

    public int Count => items.Count;
    bool ICollection.IsSynchronized => false;
    object ICollection.SyncRoot => this;
    void ICollection.CopyTo(Array array, int index)
    {
        foreach (var item in this)
            array.SetValue(item, index++);
    }

    public IEnumerator GetEnumerator()
    {
        for (var i = 0; i < items.Count; i++)
            yield return items[i];
    }

    public override string ToString() => $"{items.Name}, a list of {items.Count}";

    public override bool TryGetIndex(GetIndexBinder binder, object[] indexes, out object? result)
    {
        var at = At(indexes.Single());
        result = at >= 0 && at < items.Count ? items[(int)at] : null;
        return true;
    }

    public override bool TrySetIndex(SetIndexBinder binder, object[] indexes, object? value)
    {
        items[Index(At(indexes.Single()), items.Count)] = value;
        return true;
    }

    public override bool TryInvokeMember(InvokeMemberBinder binder, object?[]? args, out object? result)
    {
        result = null;
        switch (binder.Name, args)
        {
            case ("Add", [var item]): items.Add(item); break;
            case ("Insert", [var at, var item]): items.Insert(Index(At(at!), items.Count + 1), item); break;
            case ("RemoveAt", [var at]): items.RemoveAt(Index(At(at!), items.Count)); break;
            case ("Contains", [var item]): result = items.Contains(item); break;
            default: throw new MissingMemberException($"{items.Name} is a list, which has no {binder.Name}{LuaNames.Closest(binder.Name, ["Add", "Insert", "RemoveAt", "Contains"])}");
        }
        return true;
    }

    private int Index(long at, int count) => at >= 0 && at < count
        ? (int)at
        : throw new ArgumentOutOfRangeException(null, $"{items.Name} has {items.Count} items, and {at} is not one of them");

    private long At(object key) => LuaBindings.Unwrap(key) is double or float or int or long or byte or short or ushort or uint or sbyte && Convert.ToDouble(key) % 1 == 0
        ? Convert.ToInt64(key)
        : throw new ArgumentException($"{items.Name} is a list, which {LuaBindings.Shown(key)} is no index of");
}

/// <summary>Any list C# has.</summary>
internal sealed class ListItems(LuaBindings bindings, IList list) : ILuaItems
{
    private readonly Type _item = list.GetType() is var type && type.IsArray
        ? type.GetElementType()!
        : type.GetInterfaces().FirstOrDefault(one => one.IsGenericType && one.GetGenericTypeDefinition() == typeof(IList<>))?.GetGenericArguments()[0] ?? typeof(object);

    public IList List => list;

    public string Name => $"This list of {_item.Name}";

    public int Count => list.Count;

    public object? this[int index]
    {
        get => bindings.ToLua(list[index], _item);
        set => list[index] = Converted(value);
    }

    public void Add(object? item) => list.Add(Converted(item));

    public void Insert(int index, object? item) => list.Insert(index, Converted(item));

    public void RemoveAt(int index) => list.RemoveAt(index);

    public bool Contains(object? item) => bindings.TryConvert(item, _item, out var converted) && list.Contains(converted);

    private object? Converted(object? value) => bindings.TryConvert(value, _item, out var converted)
        ? converted
        : throw new ArgumentException($"The list holds {_item.Name}, got {LuaBindings.Shown(value)}");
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
            return members.Call(shape, $"TryGet{name}Value", [key]) is LuaResult { Values: [true, var value] } ? value : null;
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
