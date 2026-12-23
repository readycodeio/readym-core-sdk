using Microsoft.Extensions.Logging;
using Neo.IronLua;
using ReadyM.Api.DI;
using ReadyM.SDK.Attributes;
using ReadyM.SDK.Events;
using ReadyM.SDK.Services;

namespace ReadyM.SDK.Lua;

/// <summary>
/// One mod's script: its environment, and the functions it declared, which the mod's built assembly calls by index.
/// Its files run once, before the build; nothing of the game exists for it until <see cref="Start"/>.
/// </summary>
public sealed class LuaMod : IDisposable
{
    private readonly Neo.IronLua.Lua _lua = new();
    private readonly LuaGlobal _environment;
    private readonly ILogger _logger;
    private readonly List<Func<object, EventContext, object?>> _handlers = [];
    private Action<object>[] _updates = [];
    private Action<object>[] _lateUpdates = [];
    private IDependencyResolver? _services;
    private ILuaEntities? _entities;
    private bool _declaring = true;
    private bool _shared;

    internal LuaMod(string id, ILogger logger)
    {
        Id = id;
        _logger = logger;
        _environment = _lua.CreateEnvironment();
        _environment["readym"] = Api();
        _environment["print"] = new Action<object?[]>(values => _logger.LogInformation("[{Mod}] {Text}", Id, string.Join(' ', values)));
    }

    public string Id { get; }

    internal LuaDeclarations Declarations { get; } = new();

    /// <summary>Runs one of the mod's files. Line numbers in an error are the script's.</summary>
    internal void Run(string path, bool shared)
    {
        _shared = shared;
        var chunk = _lua.CompileChunk(File.ReadAllText(path), Path.GetFileName(path), new LuaCompileOptions { DebugEngine = LuaExceptionDebugger.Default });
        chunk.Run(_environment);
    }

    internal void EndDeclaring()
    {
        _declaring = false;
        _handlers.AddRange(Declarations.Handlers.Select(handler => LuaCalls.Handler(handler.Function)));
        _updates = [.. Declarations.UpdateFunctions.Select(LuaCalls.Update)];
        _lateUpdates = [.. Declarations.LateUpdateFunctions.Select(LuaCalls.Update)];
    }

    /// <summary>Called by the mod's built entry, once every registration is in.</summary>
    public void Start(IDependencyResolver services, ILuaEntities entities)
    {
        (_services, _entities) = (services, entities);
        foreach (var function in Declarations.StartFunctions)
            LuaCalls.Plain(function)();
    }

    /// <summary>Called by the mod's built update services, once a frame each.</summary>
    public void Update(UpdateTime time, bool late)
    {
        foreach (var function in late ? _lateUpdates : _updates)
            function(time);
    }

    /// <summary>Called by the mod's built handlers. The event is a copy: a script reads it.</summary>
    public void Handle(int handler, object networkEvent, EventContext context) => _handlers[handler](networkEvent, context);

    /// <summary>A filter's function returns the members it changes, as a table, or nothing.</summary>
    public object Filter(int handler, object networkEvent, EventContext context)
        => _handlers[handler](networkEvent, context) is LuaTable changes ? LuaGenerics.With(networkEvent, changes) : networkEvent;

    public void Dispose() => _lua.Dispose();

    private LuaTable Api()
    {
        var api = new LuaTable();
        api["event"] = new Func<string, LuaTable, LuaEvent>((name, options) => Declare("event", LuaReading.Event(name, options)));
        api["shape"] = new Func<string, LuaTable, LuaShape>((name, options) => Declare("shape", LuaReading.Shape(name, options)));
        api["on"] = new Action<object, string, object>(On);
        api["start"] = new Action<object>(function => { Declaring("start"); Declarations.StartFunctions.Add(function); });
        api["update"] = new Action<object>(function => { Declaring("update"); Declarations.UpdateFunctions.Add(function); });
        api["late_update"] = new Action<object>(function => { Declaring("late_update"); Declarations.LateUpdateFunctions.Add(function); });
        api["resolve"] = new Func<object, object>(service => LuaGenerics.Resolve(Started(_services), LuaReading.TypeOf(service, "resolve")));
        api["raise"] = new Action<object, LuaTable?>((declared, values) =>
            LuaGenerics.Raise(Started(_services).Resolve<INetworkedEvents>(), LuaReading.TypeOf(declared, "raise"), values ?? new LuaTable()));
        api["as"] = new Func<object, object, object?>((shape, type) => LuaGenerics.As(shape, LuaReading.TypeOf(type, "as")));

        var entities = new LuaTable();
        entities["query"] = new Func<object, Func<object?, object?, object?>>(shape =>
            LuaCalls.Iterator(LuaGenerics.Query(Started(_entities), LuaReading.TypeOf(shape, "query"))));
        entities["create"] = new Func<object, object>(shape => LuaGenerics.Create(Started(_entities), LuaReading.TypeOf(shape, "create")));
        entities["delete"] = new Func<object, bool>(shape => LuaGenerics.Delete(Started(_entities), shape));
        api["entities"] = entities;
        return api;
    }

    private static T Started<T>(T? given) where T : class
        => given ?? throw new InvalidOperationException("The game is not there yet: use this in readym.start or in a handler.");

    private T Declare<T>(string what, T declared) where T : LuaDeclared
    {
        Declaring(what);
        (_shared ? Declarations.Shared : Declarations.Own).Add(declared);
        return declared;
    }

    private void On(object networkEvent, string stage, object function)
    {
        Declaring("on");
        if (networkEvent is not LuaDeclared)
            LuaReading.TypeOf(networkEvent, "on");
        Declarations.Handlers.Add(new LuaHandler(networkEvent, LuaReading.Named<Stage>(stage, "on: stage"), function));
    }

    private void Declaring(string what)
    {
        if (!_declaring)
            throw new InvalidOperationException($"readym.{what} declares, so it is called while the file runs, not later.");
    }
}
