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
    private readonly object _forward;
    private readonly ServiceLookup _services;

    // Static keys compile to Resolve<T>(). Aliases, imported types and script services use the same syntax.
    private sealed class ServiceLookup(LuaMod mod) : LuaTable
    {
        protected override object? OnIndex(object key) => mod.Resolve(key);
    }

    public LuaGlobals(Neo.IronLua.Lua lua, LuaMod mod, LuaTypes types) : base(lua)
    {
        _mod = mod;
        _types = types;
        this["ModDirectory"] = mod.Directory;
        this["Config"] = new Func<LuaTable, LuaTable>(defaults => LuaConfig.Read(mod.Directory, defaults));
        this["Service"] = new Func<string, LuaTable?, LuaService>(mod.Service);
        _services = new ServiceLookup(mod);
        this["subscribe"] = new Func<object, object, Action>(mod.Subscribe);
        this["track"] = new Func<object, Action>(item => LuaBindings.UnwrapAdapter(item) is IDisposable registration
            ? mod.Track(registration.Dispose)
            : throw new ArgumentException("track expects a disposable registration"));
        this["callback"] = new Func<object, object, Delegate>((delegateType, function) =>
        {
            LuaMod.CheckFunction(function);
            var type = LuaReading.TypeOf(delegateType, "callback");
            if (!type.IsSubclassOf(typeof(MulticastDelegate)) || type.GetMethod("Invoke")!.ReturnType != typeof(void))
                throw new ArgumentException("callback expects a delegate type that returns void");
            return mod.Bindings.CreateHandler(type, arguments => mod.InvokeHandler(function, arguments));
        });
        this["require"] = new Func<string, object?>(mod.Require);
        // Keep the argument list in Lua until the SDK can format values or assign them to typed parameters.
        _forward = DoChunk("return function(target) return function(...) target(...) end end", "sdk-callback.lua")[0];
        this["print"] = Callback(values => mod.Print(Microsoft.Extensions.Logging.LogLevel.Information, values.Select(LuaToString).ToArray()));
        this["warn"] = Callback(values => mod.Print(Microsoft.Extensions.Logging.LogLevel.Warning, values.Select(LuaToString).ToArray()));
        this["ipairs"] = new Func<object, LuaResult>(Items);
        this["pairs"] = new Func<object, LuaResult>(all => all is LuaList ? Items(all) : LuaPairs(Table(all, "pairs")));
    }

    internal object Callback(Action<object?[]> action)
        => _mod.Bindings.Invoke(_forward, new Receiver(action))!;

    // OnCall receives Lua values, including immutable snapshots and trailing nils. Ordinary CLR
    // object[] parameters would request mutable boxes before the SDK gets to inspect the arguments.
    private sealed class Receiver(Action<object?[]> action) : LuaTable
    {
        protected override LuaResult OnCall(object[] args)
        {
            action(args is [LuaVarArg values] ? values.Values : args);
            return LuaResult.Empty;
        }
    }

    [LuaProperty]
    public T Resolve<T>() => _mod.Resolve<T>();

    // A module's own declarations become stable after its common assembly has been bound.
    // A value assigned to a global still shadows a type, including in a later chunk.
    private LuaDeclared? Declaration(string name) =>
        _mod.Declared.FirstOrDefault(d => d.Type != null && d.Name == name);

    internal Type? ResolveTypeName(string name) =>
        GetMemberValue(name, rawGet: true) is null ? _types.Find(name, _mod.Bindings)?.Type ?? Declaration(name)?.Type : null;

    protected override object? OnIndex(object key)
    {
        if (key is not string name)
            return base.OnIndex(key);

        if (name == "services")
            return _services;
        return (LuaTable?)_types.Find(name, _mod.Bindings) ?? Declaration(name) ?? throw new MissingMemberException(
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
        ?? throw new ArgumentException($"{function} takes a table or a list, got {LuaBindings.Shown(value)}");
}

/// <summary>The types of a mod a script requires by its id.</summary>
internal sealed class LuaModTypes(string id, LuaTypes types, LuaBindings bindings) : LuaTable
{
    protected override object OnIndex(object key) => key is string name && types.Find(name, bindings) is { } type
        ? type
        : throw new MissingMemberException($"{id} has no public type {key}{LuaNames.Closest(key as string, types.Names)}");
}
