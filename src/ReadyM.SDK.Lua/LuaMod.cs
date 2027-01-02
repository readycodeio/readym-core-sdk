using Microsoft.Extensions.Logging;
using Neo.IronLua;
using ReadyM.Api.DI;
using ReadyM.SDK.Attributes;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Entities;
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
    private readonly LuaMods _mods;
    internal LuaBindings Bindings { get; }
    private bool _disposed;
    private readonly LuaGlobals _environment;
    private readonly string _folder;
    private readonly ILogger _logger;

    // What each required file returned; a file that is running is there with none
    private readonly Dictionary<string, LuaResult?> _files = new(StringComparer.Ordinal);
    private readonly Dictionary<Type, ILuaEventHandlers> _handlers = [];
    private readonly List<Action> _subscriptions = [];
    private readonly Dictionary<string, LuaService> _own = new(StringComparer.Ordinal);
    private ServiceSchedule? _schedule;
    private IDependencyResolver? _services;
    internal List<object> ClientMappings { get; } = [];
    private bool _declaring;
    private bool _client;
    private bool _detached;
    private LuaSeeding? _seeding;
    private readonly Dictionary<string, LuaRpc> _contracts = new(StringComparer.Ordinal);

    /// <summary>Called from the generated entry once the SDK has registered its RPC handlers.</summary>
    public void BindRpc(string name, object handler)
    {
        var rpc = Declared.OfType<LuaRpc>().Single(contract => contract.Name == name);
        rpc.Bind(this, handler);
        _contracts.Add(name, rpc);
    }

    /// <summary>The generated handler supplies the trusted context separately from the message payload.</summary>
    public void DispatchRpc(string name, string method, params object?[] arguments)
        => _contracts[name].Dispatch(method, arguments);

    /// <summary>Called by the generated server service inside the creation of a scope.</summary>
    public void Seed(string kind, object shape) => _seeding?.Invoke(kind, shape);

    internal LuaMod(string id, string folder, LuaTypes types, ILogger logger, bool client = false, LuaMods? mods = null)
    {
        _mods = mods ?? new LuaMods();
        Bindings = new LuaBindings(_lua, _mods);
        Id = id;
        _client = client;
        _folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        _logger = logger;
        _environment = new LuaGlobals(_lua, this, types);
        _environment["gameEvents"] = new LuaTable
        {
            ["On"] = new LuaSelection(value => new Func<object, object, LuaTable?, Action>(
                (stage, function, options) => On(value, stage, function, options)))
        };
        _environment["entityEvents"] = new LuaTable
        {
            ["OnCreated"] = EntityEvent(created: true),
            ["OnDeleted"] = EntityEvent(created: false),
        };
        _environment["ClientMappings"] = new Action<object>(function =>
        {
            if (!_declaring)
                throw new InvalidOperationException("Declare ClientMappings in common.lua");
            CheckFunction(function);
            ClientMappings.Add(function);
        });
        _environment["Rpc"] = new Func<string, LuaTable, LuaRpc>((name, messages) => Declare("Rpc", new LuaRpc(name, messages)));
        _environment["ClientToServer"] = new Func<object[], LuaMessage>(types => new(LuaDirection.ClientToServer, null, types));
        _environment["ServerToClient"] = new Func<object[], LuaMessage>(types => new(LuaDirection.ServerToClient, null, types));
        _environment["ClientToClients"] = new Func<object, object[], LuaMessage>(LuaMessage.Peer);
        _environment["Seeding"] = Bindings.TypeTable(typeof(LuaSeeding));
        _environment["Archetype"] = new Func<string, LuaTable, LuaShape>((name, options) => Declare("Archetype", LuaReading.Shape(name, options, false)));
        _environment["Mixin"] = new Func<string, LuaTable, LuaShape>((name, options) => Declare("Mixin", LuaReading.Shape(name, options, true)));
        _environment["Struct"] = new Func<string, LuaTable, LuaStruct>((name, options) => Declare("Struct", LuaReading.Struct(name, options)));
        _environment["List"] = new Func<object, LuaContainer>(element => new(LuaReading.Reference(element, "List")));
        _environment["Dictionary"] = new Func<object, object, LuaContainer>((key, value) =>
            new(LuaReading.Reference(value, "Dictionary value"), LuaReading.Reference(key, "Dictionary key")));
        _environment["GameEvent"] = new Func<string, LuaTable, LuaEvent>((name, options) => Declare("GameEvent", LuaReading.Event(name, options)));
        _environment["NetworkedEvent"] = new Func<string, LuaTable, LuaEvent>((name, options) => Declare("NetworkedEvent", LuaReading.Event(name, options)));
        _environment["Enum"] = new Func<string, LuaTable, LuaEnum>((name, values) => Declare("Enum", new LuaEnum(name, values)));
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
            Run(CommonFile);
        }
        finally
        {
            _declaring = false;
        }
    }

    /// <summary>
    /// Called by the mod's built entry when it registers: handlers for every game event there is, empty until the
    /// script adds to them.
    /// </summary>
    /// <typeparam name="TMod">That entry, a type no other mod has.</typeparam>
    public void Register<TMod>(IDependencyRegistrar services)
    {
        try
        {
            foreach (var shape in Declared.OfType<LuaShape>())
                LuaShapeHandlers.Register(services, shape, this);
            foreach (var type in _mods.GameEvents())
                _handlers[type] = LuaGenerics.RegisterHandlers<TMod>(services, type, this);
        }
        catch
        {
            // The loader may continue with another package in this container.
            Detach();
            throw;
        }
    }

    /// <summary>Called by the mod's built entry once every registration is in: runs server.lua or client.lua.</summary>
    /// <remarks>One that throws leaves nothing of the mod behind that the game would still call.</remarks>
    public void Start(IDependencyResolver services, string file)
    {
        // A client mapping callback can already have failed while building the entity service.
        if (_detached)
            return;
        _services = services;
        _client = file == "client";
        if (file == "server")
            _seeding = new LuaSeeding(this);
        if (!File.Exists(PathOf(file)))
            return;

        try
        {
            if (_client)
                foreach (var bindings in services.ResolveAll<ILuaClientBindings>())
                    bindings.Install(this);
            Run(file);
            _schedule = services.Resolve<ServiceSchedule>();
            foreach (var service in _own.Values)
                _schedule.Add(service);
            if (_client && _own.Values.Any(s => s.Order.Before.Length != 0 || s.Order.After.Length != 0))
                _schedule.ValidateOrder();
        }
        catch
        {
            Detach();
            throw;
        }
    }

    internal LuaTable Globals => _environment;

    internal string Directory => _folder;

    internal ILogger Logger => _logger;

    internal LuaService Service(string name, LuaTable? options)
    {
        Started(_services);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var service = new LuaService(this, name, options);
        if (!_own.TryAdd(name, service))
            throw new ArgumentException($"{Id} already declares service {name}");
        try
        {
            _schedule?.Add(service);
            return service;
        }
        catch
        {
            _own.Remove(name);
            throw;
        }
    }

    // A client hook can run long after Init, including during Unreal startup or an ECS update.
    // Leave the rest of the client running. On the server each caller logs it and goes on, as for a C# handler.
    internal bool InvokeHandler(object function, params object?[] arguments)
        => TryCallback(() => Bindings.Invoke(function, arguments), out _);

    internal bool TryCallback<T>(Func<T> callback, out T result)
    {
        result = default!;
        if (_detached)
            return false;
        try
        {
            result = callback();
            return true;
        }
        catch (Exception ex) when (_client)
        {
            _logger.LogError(ex, "[{Mod}] client callback failed. Stopping this mod.", Id);
            Detach();
            return false;
        }
    }

    private void Detach()
    {
        if (_detached)
            return;
        _detached = true;
        foreach (var service in _own.Values.Reverse())
            _schedule?.Remove(service);
        _own.Clear();
        foreach (var handlers in _handlers.Values)
            handlers.Clear();
        foreach (var stop in _subscriptions.ToArray())
            ReleaseSubscription(stop);
        _subscriptions.Clear();
    }

    private void ReleaseSubscription(Action stop)
    {
        try
        {
            stop();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[{Mod}] failed to release a subscription during shutdown.", Id);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Detach();
        _lua.Dispose();
    }

    internal T Resolve<T>() => Started(_services).Resolve<T>();

    internal object? Resolve(object key)
    {
        var services = Started(_services);
        if (key is LuaService script)
            return _own.GetValueOrDefault(script.Key.Name) == script ? script
                : throw new ArgumentException("This service belongs to another mod.");
        var type = LuaReading.TypeOf(key, "services");
        if (type == typeof(LuaSeeding))
            return _seeding ?? throw new InvalidOperationException("Seeding runs on the server");
        return typeof(IDependencyResolver).GetMethod(nameof(IDependencyResolver.Resolve), [])!
            .MakeGenericMethod(type).Invoke(services, System.Reflection.BindingFlags.DoNotWrapExceptions, null, null, null);
    }

    internal void Print(LogLevel level, object?[] values)
        => _logger.Log(level, "[{Mod}] {Text}", Id, string.Join(' ', values.Select(value => value ?? "nil")));

    /// <summary>What the mod's file gives, or the types of a mod loaded before this one when there is no such file.</summary>
    internal object? Require(string name)
        => !File.Exists(PathOf(name)) && _mods.TypesOf(name) is { } types ? new LuaModTypes(name, types, Bindings) : Run(name)[0];

    /// <summary>
    /// Runs one of the mod's files the first time it is asked for, and gives what it returned every time. A name is a path
    /// from the mod's folder, with dots or slashes and no extension.
    /// </summary>
    private LuaResult Run(string name)
    {
        var path = PathOf(name);
        if (_files.TryGetValue(path, out var known))
            return known ?? throw new InvalidOperationException($"{name} requires itself, through the files it requires");
        if (!File.Exists(path))
            throw new FileNotFoundException($"The mod has no file {Path.GetRelativePath(_folder, path)}, and no mod loaded before it has the id {name}");

        _files[path] = null;
        try
        {
            var chunk = _lua.CompileChunk(File.ReadAllText(path), Path.GetRelativePath(_folder, path).Replace('\\', '/'),
                CompileOptions());
            return _files[path] = chunk.Run(_environment);
        }
        catch
        {
            _files.Remove(path);
            throw;
        }
    }

    private LuaCompileOptions CompileOptions()
    {
        var options = new LuaCompileOptions
        {
            DebugEngine = LuaExceptionDebugger.Default,
            ResolveEnumerator = LuaQueryBinding.Enumerator,
            ResolveTypeName = _environment.ResolveTypeName
        };
        if (_environment.GetMemberValue("services", rawGet: true) is null)
            options.RegisterGlobalMethod("services", typeof(LuaGlobals).GetMethod(nameof(LuaGlobals.Resolve))!);
        return options;
    }

    private string PathOf(string name)
    {
        var path = Path.GetFullPath(Path.Combine(_folder, name.Replace('.', '/') + ".lua"));
        return path.StartsWith(_folder + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            ? path
            : throw new ArgumentException($"{name} is outside the mod's folder");
    }

    /// <summary>
    /// Adds a function to a C# event. One that throws is logged with the mod's name, and the handlers after it still run.
    /// </summary>
    /// <returns>A function that takes it off again.</returns>
    internal Action Subscribe(object target, object function)
    {
        var (instance, raised) = target switch
        {
            Neo.IronLua.LuaEvent { Instance: { } source } member when member.Type.GetEvent(member.Name) is { } info => (source, info),
            LuaEventOf contract => (contract.Target, contract.Raised),
            _ => throw new ArgumentException($"subscribe takes a C# object's event, such as events.OnPlayerConnected, got {LuaBindings.Shown(target)}"),
        };
        if (!Neo.IronLua.Lua.RtInvokeable(function))
            throw new ArgumentException($"subscribe to {raised.Name} takes a function, got {LuaBindings.Shown(function)}");

        var handler = Bindings.CreateHandler(raised.EventHandlerType!, arguments =>
        {
            try
            {
                InvokeHandler(function, arguments);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[{Mod}] failed to handle {Event}", Id, raised.Name);
            }
        });
        raised.AddEventHandler(instance, handler);
        return Track(() => raised.RemoveEventHandler(instance, handler));
    }

    /// <summary>Runs a piece of Lua with the mod's globals.</summary>
    internal LuaResult RunForTests(string lua) => _lua.CompileChunk(lua, "test.lua", CompileOptions()).Run(_environment);

    private static T Started<T>(T? given) where T : class
        => given ?? throw new InvalidOperationException(
            "common.lua and the files it requires run before the game's services exist: do this in server.lua or client.lua, or a file it requires.");

    private T Declare<T>(string what, T declared) where T : LuaDeclared
    {
        if (!_declaring)
            throw new InvalidOperationException($"{what} declares {declared.Name}, which only common.lua and the files it requires can.");

        if (!LuaReading.Identifier(declared.Name) || Declared.Any(other => other.Name == declared.Name))
            throw new ArgumentException($"Invalid or duplicate declaration {declared.Name}");
        declared.Bindings = Bindings;
        Declared.Add(declared);
        return declared;
    }

    internal void Bind(LuaShape shape)
    {
        var type = shape.Type!;
        _mods.Shapes.Add(type, shape);
        Track(() => _mods.Shapes.Remove(type));
    }

    internal Action Track(Action detach)
    {
        // A synchronous callback can stop the mod before registration returns.
        if (_detached)
        {
            ReleaseSubscription(detach);
            return static () => { };
        }

        void Stop()
        {
            if (_subscriptions.Remove(Stop))
                detach();
        }
        _subscriptions.Add(Stop);
        return Stop;
    }

    private LuaSelection EntityEvent(bool created) => new(value => new Func<object, Action>(function =>
    {
        var name = created ? "OnCreated" : "OnDeleted";
        var type = LuaReading.TypeOf(value, name);
        if (!typeof(IArchetypeQueryable).IsAssignableFrom(type) || !type.IsValueType)
            throw new ArgumentException($"{name} takes an entity shape");
        CheckFunction(function);
        return Track(Started(_services).Resolve<EntityHandlerRegistry>().Watch(created, handle =>
        {
            if (LuaGenerics.As(handle, type) is not { } shape)
                return;

            try
            {
                InvokeHandler(function, shape);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "{Event} handler for {Shape} of mod '{Mod}' threw for entity {Entity}, it is skipped and the other handlers run",
                    name, type.Name, Id, handle.Id);
            }
        }));
    }));

    internal static void CheckFunction(object function)
    {
        if (!Neo.IronLua.Lua.RtInvokeable(function))
            throw new ArgumentException("Expected a handler function");
    }

    private Action On(object gameEvent, object stage, object function, LuaTable? options)
    {
        Started(_services);
        var type = LuaReading.TypeOf(gameEvent, "On");
        if (!_handlers.TryGetValue(type, out var handlers))
            throw new ArgumentException($"{type.Name} is not a game event");
        if (LuaBindings.Unwrap(stage) is not Stage whenToRun || !Enum.IsDefined(whenToRun))
            throw new ArgumentException("On takes a Stage value");
        if (_client && (whenToRun is Stage.Validate or Stage.Filter
            || whenToRun == Stage.Rejected && !type.IsAssignableTo(typeof(INetworkedEvent))))
            throw new ArgumentException($"Stage.{whenToRun} only runs on the server for {type.Name}");
        CheckFunction(function);
        if (options?["After"] is not (null or string))
            throw new ArgumentException("After takes a mod id");
        if (options?["SkipOnRaisingClient"] is not (null or bool))
            throw new ArgumentException("SkipOnRaisingClient takes a boolean");
        var skip = options?["SkipOnRaisingClient"] is true;
        if (skip && whenToRun != Stage.Apply)
            throw new ArgumentException("SkipOnRaisingClient only applies to Stage.Apply");
        return Track(handlers.Add(whenToRun, function, options?["After"] as string, skip));
    }
}
