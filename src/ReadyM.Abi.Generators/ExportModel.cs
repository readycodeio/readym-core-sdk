using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace ReadyM.Abi.Generators;

/// <summary>The value kinds the PoC carries; mirrors ReadyM.Abi.RmValueKind, which a netstandard2.0 generator cannot reference.</summary>
internal enum Kind
{
    Void,
    Bool,
    I32,
    U32,
    I64,
    F64,
    Str,

    /// <summary>An Action or Action&lt;...&gt; parameter: a function of the caller's, crossing as a Ref.</summary>
    Fn,

    /// <summary>An unmanaged struct, crossing as its bytes.</summary>
    Bytes,

    /// <summary>An enum, crossing as its number.</summary>
    Enum,

    /// <summary>An entity, by its handle or as a shape or mixin, crossing as its identity.</summary>
    Entity,
}

/// <summary>A type as it crosses: its kind, the C# type when the kind alone does not say it, and its spelling in the Lua schema when that is not the kind's own.</summary>
internal sealed record ExportType(Kind Kind, string CSharp = "", string Lua = "")
{
    public static implicit operator ExportType(Kind kind) => new(kind);
}

/// <summary>
/// One exported interface: where it lives, its Lua module name, and its methods. Declared is where it comes from when the
/// generator writes the interface too: a Lua file ("TestMod2.Counter in main.lua") or another mod ("OtherMod.IGreeter of
/// OtherMod"); null for this assembly's own [SdkExport] one.
/// </summary>
internal sealed record ExportModel(string Namespace, string Name, string FullName, string Module, string ImplName, EquatableArray<ExportMethod> Methods, string? Declared = null, bool Internal = false)
{
    /// <summary>The enums the interface names that its own assembly declares: a mod that calls it from C# is given a copy of each.</summary>
    public EquatableArray<ExportEnum> Enums { get; init; } = new([]);
}

/// <summary>An enum as a copy of it is written: its full name and its values, as "Name = number".</summary>
internal sealed record ExportEnum(string FullName, EquatableArray<string> Values);

/// <summary>One method: its C# and Lua names, function id and the constant naming it, parameters, return and doc lines.</summary>
/// <remarks>
/// Out: what a try pattern finds, the method's second result, with the name of its out parameter. Event: "add" for the
/// subscribing half of the event of that name, "off" for what ends any of the interface's subscriptions; empty otherwise.
/// </remarks>
internal sealed record ExportMethod(
    string Name, string LuaName, ulong Fn, string FnConst, EquatableArray<ExportParam> Params, ExportType Ret, EquatableArray<string> Doc = default,
    ExportType? Out = null, string OutName = "", string Event = "");

/// <summary>
/// One value that crosses; FnParams lists a function's own arguments. A record parameter crosses as its properties, one
/// value each: Record is then the parameter's name, RecordType its C# type, Name the property, and Nullable says an
/// empty text stands for no text.
/// </summary>
/// <remarks>
/// Optional: a member of a record another mod declares. This mod's copy of the record cannot know what the record
/// gives a member nobody set, so each is nullable there, and one left null is not sent.
/// </remarks>
internal sealed record ExportParam(string Name, ExportType Type, EquatableArray<ExportType> FnParams, string Record = "", string RecordType = "", bool Nullable = false, bool Optional = false)
{
    public Kind Kind => Type.Kind;
}

/// <summary>An immutable array compared by its items, so the incremental pipeline caches models.</summary>
internal readonly struct EquatableArray<T>(T[] items) : IEquatable<EquatableArray<T>>, IEnumerable<T>
{
    private readonly T[] _items = items;

    public T[] Items => _items ?? [];
    public int Length => Items.Length;
    public T this[int index] => Items[index];

    public bool Equals(EquatableArray<T> other) => Items.SequenceEqual(other.Items);
    public override bool Equals(object? obj) => obj is EquatableArray<T> other && Equals(other);

    public override int GetHashCode()
    {
        var hash = 17;
        foreach (var item in Items)
            hash = hash * 31 + (item?.GetHashCode() ?? 0);
        return hash;
    }

    public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)Items).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => Items.GetEnumerator();
}
