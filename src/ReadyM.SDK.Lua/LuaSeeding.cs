using Neo.IronLua;

namespace ReadyM.SDK.Lua;

/// <summary>A mod's subscriptions. Multicast delegates keep the current invocation stable if a callback removes itself.</summary>
internal sealed class LuaHook(LuaMod mod)
{
    private event Action<object?[]>? Handlers;

    public Action Subscribe(LuaTable self, object function)
    {
        LuaMod.CheckFunction(function);
        void Call(object?[] values) => LuaDelegates.Invoke(function, values);
        Handlers += Call;
        return mod.Track(() => Handlers -= Call);
    }

    public void Invoke(params object?[] values) => Handlers?.Invoke(values);
}

/// <summary>The server's four creation hooks. The SDK calls these in the same order as C# seeders.</summary>
internal sealed class LuaSeeding : LuaTable
{
    internal static readonly string[] Kinds = ["World", "Dimension", "Area", "Cell"];
    private readonly Dictionary<string, LuaHook> _hooks = [];

    public LuaSeeding(LuaMod mod)
    {
        foreach (var kind in Kinds)
        {
            var hook = new LuaHook(mod);
            _hooks.Add(kind, hook);
            this["On" + kind] = new Func<LuaTable, object, Action>(hook.Subscribe);
        }
    }

    public void Invoke(string kind, object shape) => _hooks[kind].Invoke(shape);
}
