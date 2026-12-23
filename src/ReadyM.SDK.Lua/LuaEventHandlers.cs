using ReadyM.SDK.Attributes;
using ReadyM.SDK.Events;

namespace ReadyM.SDK.Lua;

internal interface ILuaEventHandlers
{
    void Add(Stage stage, Func<object, EventContext, object?> function);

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
    private readonly Func<object, EventContext, object?>[][] _stages = [.. Enum.GetValues<Stage>().Select(_ => Array.Empty<Func<object, EventContext, object?>>())];

    public string Mod => mod.Id;

    public IReadOnlyList<string> After => [];

    public void Add(Stage stage, Func<object, EventContext, object?> function) => _stages[(int)stage] = [.. _stages[(int)stage], function];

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
            var result = function(networkEvent, context);
            if (stage == Stage.Filter && result is Neo.IronLua.LuaTable changes)
                networkEvent = (T)LuaGenerics.With(networkEvent, changes, mod);
            if (stage is Stage.Validate or Stage.Filter && context.IsCancelled)
                return;
        }
    }
}
