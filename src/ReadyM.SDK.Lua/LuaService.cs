using Neo.IronLua;
using ReadyM.SDK.Attributes;
using ReadyM.SDK.Services;

namespace ReadyM.SDK.Lua;

/// <summary>One table holds the methods and state for the whole lifetime of a service.</summary>
internal sealed class LuaService(string mod, string name, LuaTable? options) : LuaTable, IScriptService
{
    private bool _started;
    private bool _disposed;
    public ServiceKey Key { get; } = new(null, mod, name);
    public ServiceSwitch Switch { get; } = new();
    public (int Priority, ServiceKey[] Before, ServiceKey[] After) Order { get; } =
        (Priority(options?["Priority"]), Targets(options, "Before"), Targets(options, "After"));

    private static int Priority(object? value)
        => value is null ? UpdateOrderAttribute.DefaultPriority
            : LuaValues.ToCSharp(value, typeof(int), out var number) is not null ? (int)number!
            : throw new ArgumentException("Priority must be an integer");

    private static ServiceKey[] Targets(LuaTable? options, string field) => options?[field] switch
    {
        null => [],
        LuaTable list => [.. list.ArrayList.Select(KeyOf)],
        _ => throw new ArgumentException($"{field} takes a list of services"),
    };

    internal static ServiceKey KeyOf(object value)
    {
        if (value is LuaService service)
            return service.Key;
        var type = LuaReading.TypeOf(value, "service");
        return typeof(IService).IsAssignableFrom(type) ? ServiceKey.Of(type)
            : throw new ArgumentException($"{type.Name} is not a service");
    }

    public void Start()
    {
        if (_disposed || _started)
            return;
        _started = true;
        CallHook("Start");
        Switched(true);
    }

    public void Switched(bool enabled) => CallHook(enabled ? "OnEnabled" : "OnDisabled");

    public void Update(in UpdateTime time)
    {
        if (_started && !_disposed && Switch.On && this["Update"] is { } function)
            LuaDelegates.Invoke(function, this, time);
    }

    private void CallHook(string hook)
    {
        if (this[hook] is { } function)
            LuaDelegates.Invoke(function, this);
    }

    public void Stop()
    {
        if (!_disposed && _started)
        {
            _disposed = true;
            CallHook("Stop");
        }
    }

    internal static LuaTable Switches(ServiceSwitchboard board) => new()
    {
        ["Enable"] = new LuaSelection(value => new Action(() => board.Request(KeyOf(value), true))),
        ["Disable"] = new LuaSelection(value => new Action(() => board.Request(KeyOf(value), false))),
        ["IsEnabled"] = new LuaSelection(value => new Func<bool>(() => board.IsEnabled(KeyOf(value)))),
    };
}

/// <summary>Bracket selection for helpers that can also take a script declaration.</summary>
internal sealed class LuaSelection(Func<object, Delegate> select) : LuaTable
{
    protected override object OnIndex(object key) => select(key);
}
