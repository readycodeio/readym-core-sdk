using System.Collections;
using Neo.IronLua;

namespace ReadyM.SDK.Lua;

/// <summary>
/// What a mod's files find without a line of their own: Lua's functions, the mod's, and the SDK's types by name. A name
/// that is nowhere is an error, since nil would hide a mistyped one.
/// </summary>
internal sealed class LuaGlobals : LuaGlobal
{
    private readonly LuaMod _mod;
    private readonly LuaTypes _types;

    public LuaGlobals(Neo.IronLua.Lua lua, LuaMod mod, LuaTypes types) : base(lua)
    {
        _mod = mod;
        _types = types;
        this["ModDirectory"] = mod.Directory;
        this["Config"] = new Func<LuaTable, LuaTable>(defaults => LuaConfig.Read(mod.Directory, defaults));
        this["Service"] = new Func<string, LuaTable?, LuaService>(mod.Service);
        this["inject"] = new Func<object, object?>(mod.Inject);
        this["require"] = new Func<string, object?>(mod.Require);
        this["print"] = new Action<object?[]>(values => mod.Print(Microsoft.Extensions.Logging.LogLevel.Information, values));
        this["warn"] = new Action<object?[]>(values => mod.Print(Microsoft.Extensions.Logging.LogLevel.Warning, values));
        this["ipairs"] = new Func<object, LuaResult>(Items);
        this["pairs"] = new Func<object, LuaResult>(all => all is LuaList ? Items(all) : LuaPairs(Table(all, "pairs")));
    }

    [LuaProperty]
    public T Resolve<T>() => _mod.Resolve<T>();

    // Only the SDK catalog is stable. A script can reassign even a global that holds a type token.
    internal Type? ResolveTypeName(string name) =>
        GetMemberValue(name, rawGet: true) is null ? _types.Find(name)?.Type : null;

    protected override object? OnIndex(object key)
    {
        if (key is not string name)
            return base.OnIndex(key);

        return _types.Find(name) ?? throw new MissingMemberException(
            $"There is no {name}{LuaNames.Closest(name, _types.Names.Concat(Members.Keys))}. A global has to be given a value before it is read.");
    }

    // The index and the item, for a list of C#'s as for a table
    private static LuaResult Items(object all)
    {
        if (all is not LuaList list)
            return LuaIPairs(Table(all, "ipairs"));

        var walk = ((IEnumerable)list).GetEnumerator();
        var at = 0;
        return new LuaResult(new Func<object, object, LuaResult>((_, _) => walk.MoveNext() ? new LuaResult(at++, walk.Current) : new LuaResult([null])), list, -1);
    }

    private static LuaTable Table(object? value, string function) => value as LuaTable
        ?? throw new ArgumentException($"{function} takes a table or a list, got {LuaValues.Shown(value)}");
}

/// <summary>The types of a mod a script requires by its id.</summary>
internal sealed class LuaModTypes(string id, LuaTypes types) : LuaTable
{
    protected override object OnIndex(object key) => key is string name && types.Find(name) is { } type
        ? type
        : throw new MissingMemberException($"{id} has no public type {key}{LuaNames.Closest(key as string, types.Names)}");
}
