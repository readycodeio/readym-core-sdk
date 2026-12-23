using Microsoft.Extensions.Logging;
using Neo.IronLua;
using ReadyM.Api.DI;
using ReadyM.Api.Idents;
using ReadyM.SDK.Archetypes;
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
        => _handlers[handler](networkEvent, context) is LuaTable changes ? LuaGenerics.With(networkEvent, changes, this) : networkEvent;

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
            LuaGenerics.Raise(Started(_services).Resolve<INetworkedEvents>(), LuaReading.TypeOf(declared, "raise"), values ?? new LuaTable(), this));
        api["as"] = new Func<object, object, object?>((shape, type) => LuaGenerics.As(shape, LuaReading.TypeOf(type, "as")));

        api["new"] = new Func<object, LuaTable?, object>((type, members) =>
            LuaGenerics.With(Activator.CreateInstance(LuaReading.TypeOf(type, "new"))!, members ?? new LuaTable(), this));
        api["with"] = new Func<object, LuaTable, object>((value, members) => LuaGenerics.With(value, members, this));
        api["generic"] = new Func<object, object?[], object>((method, types) => method is ILuaMethod { Instance: { } instance } named
            ? new Func<object?[], LuaResult>(new LuaGenericMethod(instance, named.Name, Types(types, "generic"), this).Call)
            : throw new ArgumentException($"generic takes a C# object's method, such as entities.Create, got {method ?? "nil"}"));
        api["subscribe"] = new Func<object, object, Action>(Subscribe);
        api["each"] = new Func<System.Collections.IEnumerable, Func<object?, object?, object?>>(LuaQuery.Each);
        api["entities"] = Entities();
        return api;
    }

    // What a script does with entities. Those that are one generic call of the SDK's are that call
    private LuaTable Entities()
    {
        var entities = new LuaTable();
        entities["query"] = new Func<object, object?[], LuaQuery>((shape, more) =>
        {
            var (first, others) = (LuaReading.TypeOf(shape, "query"), Types(more, "query"));
            return new LuaQuery((scope, dimension) => LuaGenerics.Query(Started(_entities), first, As<Scope>(scope), As<DimensionId>(dimension))
                .Select(entity => others.Select(other => LuaGenerics.As(entity, other)).Prepend(entity).ToArray())
                .Where(shapes => !shapes.Contains(null)).ToList());
        });
        entities["create"] = new Func<object, object?[], object?>((shape, scopeAndOwner) => Call("Create", [LuaReading.TypeOf(shape, "create")], scopeAndOwner)[0]);
        entities["delete"] = new Func<object, bool>(entity => LuaGenerics.Delete(Started(_entities), entity));
        entities["lookup"] = new Func<object, object, object?>((shape, key) => Found(Call("TryLookup", [LuaReading.TypeOf(shape, "lookup")], key)));
        entities["scope_of"] = new Func<object, object, object?>((entity, scope) =>
            Found(Call("TryGetScope", [entity.GetType(), LuaReading.TypeOf(scope, "scope_of")], entity)));
        entities["is_valid"] = new Func<object?, bool>(entity => entity is IEntityShape shape && shape.Handle.IsAlive());
        entities["make_resident"] = new Action<object, object?[]>((entity, cell) => Call("MakeResident", [entity.GetType()], [entity, .. cell]));
        entities["end_residency"] = new Action<object>(entity => Call("EndResidency", [entity.GetType()], entity));
        entities["is_resident"] = new Func<object, bool>(entity => Call("IsResident", [entity.GetType()], entity)[0] is true);
        entities["world"] = new Func<object>(() => Started(_entities).Base.World);
        return entities;

        LuaResult Call(string method, Type[] types, params object?[] arguments)
            => new LuaGenericMethod(Started(_entities).Base, method, types, this).Call(arguments);

        static object? Found(LuaResult result) => result[0] is true ? result[1] : null;

        T? As<T>(object? value) where T : struct
            => LuaConvert.Convert(value, typeof(T?), this, out var converted) is not null
                ? (T?)converted
                : throw new ArgumentException($"{value} is no {typeof(T).Name}");
    }

    /// <summary>
    /// Adds a function to a C# event. One that throws is logged with the mod's name, and the handlers after it still run.
    /// </summary>
    /// <returns>A function that takes it off again.</returns>
    private Action Subscribe(object target, object function)
    {
        if (target is not Neo.IronLua.LuaEvent || target is not ILuaMethod { Instance: { } instance } named)
            throw new ArgumentException($"subscribe takes a C# object's event, such as events.OnPlayerConnected, got {target ?? "nil"}");
        if (!Neo.IronLua.Lua.RtInvokeable(function))
            throw new ArgumentException($"subscribe to {named.Name} takes a function, got {function ?? "nil"}");

        var raised = named.Type.GetEvent(named.Name)!;
        var handler = LuaDelegates.Create(raised.EventHandlerType!, new Func<object?[], object?>(arguments =>
        {
            try
            {
                return LuaDelegates.Invoke(function, arguments);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[{Mod}] failed to handle {Event}", Id, named.Name);
                return null;
            }
        }), this);
        raised.AddEventHandler(instance, handler);
        return () => raised.RemoveEventHandler(instance, handler);
    }

    private static Type[] Types(object?[]? types, string what) => [.. (types ?? []).Select(type => LuaReading.TypeOf(type, what))];

    /// <summary>Runs a piece of Lua with the mod's globals.</summary>
    internal LuaResult RunForTests(string lua) => _lua.CompileChunk(lua, "test.lua", new LuaCompileOptions { DebugEngine = LuaExceptionDebugger.Default }).Run(_environment);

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
