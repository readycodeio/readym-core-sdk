using Microsoft.Extensions.Logging;
using ReadyM.SDK.Attributes;
using ReadyM.SDK.Events;

namespace ReadyM.SDK.Lua;

internal interface ILuaEventHandlers
{
    Action Add(Stage stage, object function, string? after, bool skipOnRaisingClient);
    void Clear();
}

/// <summary>One handler group per event and mod. A running stage keeps its original snapshot.</summary>
internal sealed class LuaEventHandlers<T, TMod>(LuaMod mod) : IGameEventHandlers<T>, ILuaEventHandlers, IChangingEventOrder
    where T : struct, INetworkedEvent
{
    private sealed class Registration(object function, string? after, bool skipOnRaisingClient)
    {
        public object Function => function;
        public bool SkipOnRaisingClient => skipOnRaisingClient;
        public string? After => after;
    }

    private readonly Registration[][] _stages = [.. Enum.GetValues<Stage>().Select(_ => Array.Empty<Registration>())];
    public string Mod => mod.Id;
    public IReadOnlyList<string> After { get; private set; } = [];
    public event Action? OrderChanged;

    public Action Add(Stage stage, object function, string? after, bool skipOnRaisingClient)
    {
        var row = new Registration(function, after, skipOnRaisingClient);
        var index = (int)stage;
        var before = _stages[index];
        _stages[index] = [.. before, row];
        try
        {
            if (after is not null)
                Reorder();
        }
        catch
        {
            _stages[index] = before;
            Reorder();
            throw;
        }
        return () =>
        {
            _stages[index] = [.. _stages[index].Where(other => other != row)];
            if (after is not null)
                Reorder();
        };
    }

    private void Reorder()
    {
        After = _stages.SelectMany(stage => stage).Select(row => row.After).OfType<string>().Distinct().ToArray();
        OrderChanged?.Invoke();
    }

    public void Clear()
    {
        for (var i = 0; i < _stages.Length; i++)
            _stages[i] = [];
        if (After.Count != 0)
            Reorder();
    }

    public void Run(Stage stage, ref T networkEvent, EventContext context)
    {
        foreach (var row in _stages[(int)stage])
        {
            if (row.SkipOnRaisingClient && context.IsRaisingClient)
                continue;
            try
            {
                if (stage == Stage.Filter)
                {
                    using var view = new LuaEventView<T>(mod.Bindings, networkEvent);
                    if (!mod.InvokeHandler(row.Function, view, Neo.IronLua.LuaArgument.ByValue(context).Value))
                        return;
                    networkEvent = view.Result;
                }
                else if (!mod.InvokeHandler(row.Function, Neo.IronLua.LuaArgument.ByValue(networkEvent).Value,
                    Neo.IronLua.LuaArgument.ByValue(context).Value))
                    return;
            }
            catch (Exception ex)
            {
                var decides = stage is Stage.Validate or Stage.Filter;
                mod.Logger.LogError(ex, "Event handler of mod '{Mod}' threw at Stage.{Stage} of {Event} from {Origin}, {Consequence}",
                    mod.Id, stage, typeof(T).Name, context.Origin, decides ? "the event is refused" : "it is skipped for this event");

                // An event that a handler failed to check is refused, as if the handler had refused it
                if (decides)
                    context.Cancel();
            }
            if (stage is Stage.Validate or Stage.Filter && context.IsCancelled)
                return;
        }
    }
}
