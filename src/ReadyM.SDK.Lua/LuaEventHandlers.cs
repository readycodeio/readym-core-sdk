using ReadyM.SDK.Attributes;
using ReadyM.SDK.Events;

namespace ReadyM.SDK.Lua;

internal interface ILuaEventHandlers
{
    void Add(Stage stage, object function);

    void Clear();
}

/// <summary>
/// One mod's functions for one networked event. There is one for every event there is, registered when the mod is, so
/// that a script adds its functions whenever it runs.
/// </summary>
/// <typeparam name="TMod">
/// The entry of the mod's own assembly. The container keeps one registration for each implementation of a role, so two
/// mods' handlers have to be of two types.
/// </typeparam>
internal sealed class LuaEventHandlers<T, TMod>(LuaMod mod) : INetworkedEventHandlers<T>, ILuaEventHandlers where T : struct, INetworkedEvent
{
    // Each stage's array is replaced whole, so a stage that is running is not changed by a function it runs
    private readonly object[][] _stages = [.. Enum.GetValues<Stage>().Select(_ => Array.Empty<object>())];

    public string Mod => mod.Id;

    public IReadOnlyList<string> After => [];

    public void Add(Stage stage, object function) => _stages[(int)stage] = [.. _stages[(int)stage], function];

    public void Clear()
    {
        for (var i = 0; i < _stages.Length; i++)
            _stages[i] = [];
    }

    /// <summary>
    /// A function gets a copy of the event. A filter's returns the members it changes, as a table, or nothing. A cancel
    /// ends the stage, as it does for a C# mod's.
    /// </summary>
    public void Run(Stage stage, ref T networkEvent, EventContext context)
    {
        foreach (var function in _stages[(int)stage])
        {
            var result = LuaDelegates.Invoke(function, networkEvent, context);
            if (stage == Stage.Filter && result is Neo.IronLua.LuaTable changes)
                networkEvent = (T)With(networkEvent, changes);
            if (stage is Stage.Validate or Stage.Filter && context.IsCancelled)
                return;
        }
    }

    // FixMe(2026-12-23-lua-parity-services): a filter gives back a table of what it changes. It assigns to the event then.
    private static object With(object networkEvent, Neo.IronLua.LuaTable changes)
    {
        foreach (var (name, value) in changes.Members)
            LuaValues.Set(networkEvent, typeof(T).GetProperty(name) ?? throw new ArgumentException($"{typeof(T).Name} has no {name}"), value);
        return networkEvent;
    }
}
