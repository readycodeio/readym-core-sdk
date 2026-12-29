using ReadyM.SDK.Attributes;
using ReadyM.SDK.Events;

namespace ReadyM.SDK.Lua;

internal interface ILuaEventHandlers
{
    Action Add(Stage stage, object function, string? after);
    void Clear();
}

/// <summary>One handler group per event and mod. A running stage keeps its original snapshot.</summary>
internal sealed class LuaEventHandlers<T, TMod>(LuaMod mod) : INetworkedEventHandlers<T>, ILuaEventHandlers, IChangingEventOrder
    where T : struct, INetworkedEvent
{
    private sealed class Registration(object function, string? after)
    {
        public object Function => function;
        public string? After => after;
    }

    private readonly Registration[][] _stages = [.. Enum.GetValues<Stage>().Select(_ => Array.Empty<Registration>())];
    public string Mod => mod.Id;
    public IReadOnlyList<string> After { get; private set; } = [];
    public event Action? OrderChanged;

    public Action Add(Stage stage, object function, string? after)
    {
        var row = new Registration(function, after);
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
            if (stage == Stage.Filter)
            {
                using var view = new LuaEventView<T>(networkEvent);
                LuaDelegates.Invoke(row.Function, view, context);
                networkEvent = view.Result;
            }
            else
                LuaDelegates.Invoke(row.Function, networkEvent, context);
            if (stage is Stage.Validate or Stage.Filter && context.IsCancelled)
                return;
        }
    }
}
