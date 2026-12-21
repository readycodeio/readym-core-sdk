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
}

/// <summary>
/// One exported interface: where it lives, its Lua module name, and its methods. Declared is where it comes from when the
/// generator writes the interface too: a Lua file ("TestMod2.Counter in main.lua") or another mod ("OtherMod.IGreeter of
/// OtherMod"); null for this assembly's own [SdkExport] one.
/// </summary>
internal sealed record ExportModel(string Namespace, string Name, string FullName, string Module, string ImplName, EquatableArray<ExportMethod> Methods, string? Declared = null, bool Internal = false);

/// <summary>One method: its C# and Lua names, function id and the constant naming it, parameters, return and doc lines.</summary>
internal sealed record ExportMethod(string Name, string LuaName, ulong Fn, string FnConst, EquatableArray<ExportParam> Params, Kind Ret, EquatableArray<string> Doc = default);

/// <summary>A parameter; FnParams lists an Fn parameter's own argument kinds.</summary>
internal sealed record ExportParam(string Name, Kind Kind, EquatableArray<Kind> FnParams);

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
