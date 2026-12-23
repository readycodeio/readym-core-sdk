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
/// One mod's Lua files, which share their globals. common.lua and what it requires run when the mod loads, and declare
/// its types; server.lua or client.lua and what it requires run once the game's services exist, and do the rest.
/// </summary>
public sealed class LuaMod : IDisposable
{
    private const string CommonFile = "common";

    private readonly Neo.IronLua.Lua _lua = new();
    private readonly LuaGlobal _environment;
    private readonly string _folder;
    private readonly ILogger _logger;

    // What each required file returned; a file that is running is there with none
    private readonly Dictionary<string, LuaResult?> _files = new(StringComparer.Ordinal);
    private readonly Dictionary<Type, ILuaEventHandlers> _handlers = [];
    private readonly List<Action> _subscriptions = [];
    private Action<object>[] _updates = [];
    private Action<object>[] _lateUpdates = [];
    private IDependencyResolver? _services;
    private ILuaEntities? _entities;
    private bool _declaring;

    internal LuaMod(string id, string folder, ILogger logger)
    {
        Id = id;
        _folder = folder;
        _logger = logger;
        _environment = _lua.CreateEnvironment();
        _environment["readym"] = Api();
        _environment["inject"] = new Func<object, object>(service => LuaGenerics.Resolve(Started(_services), LuaReading.TypeOf(service, "inject")));
        _environment["require"] = new Func<string, object?>(name => Require(name)[0]);
        _environment["print"] = new Action<object?[]>(values => _logger.LogInformation("[{Mod}] {Text}", Id, string.Join(' ', values)));
    }

    public string Id { get; }

    /// <summary>The types the mod declares, in order.</summary>
    internal List<LuaDeclared> Declared { get; } = [];

    /// <summary>Runs common.lua, if the mod has one, before the game's services exist.</summary>
    internal void Declare()
    {
        if (!File.Exists(PathOf(CommonFile)))
            return;

        _declaring = true;
        try
        {
            Require(CommonFile);
        }
        finally
        {
            _declaring = false;
        }
    }

    /// <summary>
    /// Called by the mod's built entry when it registers: handlers for every networked event there is, empty until the
    /// script adds to them.
    /// </summary>
    /// <typeparam name="TMod">That entry, a type no other mod has.</typeparam>
    public void Register<TMod>(IDependencyRegistrar services)
    {
        foreach (var type in LuaMods.NetworkedEvents())
            _handlers[type] = LuaGenerics.RegisterHandlers<TMod>(services, type, this);
    }

    /// <summary>Called by the mod's built entry once every registration is in: runs server.lua or client.lua.</summary>
    /// <remarks>One that throws leaves nothing of the mod behind that the game would still call.</remarks>
    public void Start(IDependencyResolver services, ILuaEntities entities, string file)
    {
        (_services, _entities) = (services, entities);
        if (!File.Exists(PathOf(file)))
            return;

        try
        {
            Require(file);
        }
        catch
        {
            (_updates, _lateUpdates) = ([], []);
            foreach (var handlers in _handlers.Values)
                handlers.Clear();
            foreach (var stop in _subscriptions)
                stop();
            throw;
        }
    }

    /// <summary>Called by the mod's built update services, once a frame each.</summary>
    public void Update(UpdateTime time, bool late)
    {
        foreach (var function in late ? _lateUpdates : _updates)
            function(time);
    }

    public void Dispose() => _lua.Dispose();

    /// <summary>
    /// Runs one of the mod's files the first time it is asked for, and gives what it returned every time. A name is a path
    /// from the mod's folder, with dots or slashes and no extension.
    /// </summary>
    private LuaResult Require(string name)
    {
        var path = PathOf(name);
        if (_files.TryGetValue(path, out var known))
            return known ?? throw new InvalidOperationException($"{name} requires itself, through the files it requires");
        if (!File.Exists(path))
            throw new FileNotFoundException($"The mod has no file {Path.GetRelativePath(_folder, path)}");

        _files[path] = null;
        try
        {
            var chunk = _lua.CompileChunk(File.ReadAllText(path), Path.GetRelativePath(_folder, path).Replace('\\', '/'),
                new LuaCompileOptions { DebugEngine = LuaExceptionDebugger.Default });
            return _files[path] = chunk.Run(_environment);
        }
        catch
        {
            _files.Remove(path);
            throw;
        }
    }

    private string PathOf(string name)
    {
        var path = Path.GetFullPath(Path.Combine(_folder, name.Replace('.', '/') + ".lua"));
        return path.StartsWith(Path.GetFullPath(_folder) + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            ? path
            : throw new ArgumentException($"{name} is outside the mod's folder");
    }

    private LuaTable Api()
    {
        var api = new LuaTable();
        api["event"] = new Func<string, LuaTable, LuaEvent>((name, options) => Declare("event", LuaReading.Event(name, options)));
        api["shape"] = new Func<string, LuaTable, LuaShape>((name, options) => Declare("shape", LuaReading.Shape(name, options)));
        api["on"] = new Action<object, string, object>(On);
        api["update"] = new Action<object>(function => { Started(_services); _updates = [.. _updates, LuaCalls.Update(function)]; });
        api["late_update"] = new Action<object>(function => { Started(_services); _lateUpdates = [.. _lateUpdates, LuaCalls.Update(function)]; });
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
        Action stop = () => raised.RemoveEventHandler(instance, handler);
        _subscriptions.Add(stop);
        return stop;
    }

    private static Type[] Types(object?[]? types, string what) => [.. (types ?? []).Select(type => LuaReading.TypeOf(type, what))];

    /// <summary>Runs a piece of Lua with the mod's globals.</summary>
    internal LuaResult RunForTests(string lua) => _lua.CompileChunk(lua, "test.lua", new LuaCompileOptions { DebugEngine = LuaExceptionDebugger.Default }).Run(_environment);

    private static T Started<T>(T? given) where T : class
        => given ?? throw new InvalidOperationException(
            "common.lua and the files it requires run before the game's services exist: do this in server.lua or a file it requires.");

    private T Declare<T>(string what, T declared) where T : LuaDeclared
    {
        if (!_declaring)
            throw new InvalidOperationException($"readym.{what} declares {declared.Name}, which only common.lua and the files it requires can.");

        Declared.Add(declared);
        return declared;
    }

    private void On(object networkEvent, string stage, object function)
    {
        Started(_services);
        var type = LuaReading.TypeOf(networkEvent, "on");
        if (!_handlers.TryGetValue(type, out var handlers))
            throw new ArgumentException($"{type.Name} is no networked event");
        handlers.Add(LuaReading.Named<Stage>(stage, "on: stage"), LuaCalls.Handler(function));
    }
}
