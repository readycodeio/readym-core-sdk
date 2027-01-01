using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging;
using ReadyM.SDK.Events;

namespace ReadyM.SDK.Lua;

/// <summary>The loader supplies the script to the generated entry before registration.</summary>
public interface ILuaModEntry
{
    LuaMod Script { set; }
}

/// <summary>
/// Builds a mod's Lua files into the assemblies its loader then loads as any mod's: runs common.lua, writes
/// the types it declared as C#, and compiles them, and the mod's entry, with the SDK's generators.
/// </summary>
public sealed class LuaMods : IDisposable
{
    private readonly Dictionary<string, LuaMod> _built = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LuaTypes> _loaded = new(StringComparer.Ordinal);
    private readonly HashSet<Assembly> _assemblies = [];
    internal Dictionary<Type, LuaShape> Shapes { get; } = [];

    public LuaMod Of(string id) => _built[id];

    internal LuaTypes? TypesOf(string id) => _loaded.GetValueOrDefault(id);

    // Side scripts start after all packages are known. A later package may extend an earlier one.
    public void Include(IReadOnlyCollection<Assembly> assemblies)
    {
        _assemblies.UnionWith(assemblies);
        foreach (var script in _built.Values)
            script.Bindings.AddFrom(assemblies);
    }

    internal LuaBindings CreateBindings()
    {
        var bindings = new LuaBindings(null, this);
        bindings.AddFrom(_assemblies);
        return bindings;
    }

    public void Dispose()
    {
        foreach (var script in _built.Values)
            script.Dispose();
        _built.Clear();
        _loaded.Clear();
        _assemblies.Clear();
    }

    /// <summary>Build a Lua entry and its optional common assembly, or return null for a precompiled package.</summary>
    public (Assembly Entry, Assembly? Common)? Build(
        ModCompiler compiler, string id, string folder, string side, IReadOnlyList<Assembly> sdk, IReadOnlyList<Assembly> loaded, ILogger logger)
    {
        if (!File.Exists(Path.Combine(folder, "common.lua")) && !File.Exists(Path.Combine(folder, side.ToLowerInvariant() + ".lua")))
            return null;

        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        Include(LuaTypes.WithReferences([.. sdk, .. loaded]));
        var mod = new LuaMod(id, folder, LuaTypes.OfTheSdk(sdk, loaded), logger, client: side == "Client", mods: this);
        try
        {
            mod.Bindings.AddFrom(_assemblies);
            mod.Declare();
            var ran = System.Diagnostics.Stopwatch.GetElapsedTime(started);
            var ns = NamespaceOf(id);
            var references = compiler.ReferencesOf([typeof(LuaMods).Assembly, .. sdk, .. loaded]);
            // Compile both images before loading either. A failed side must leave no orphan common types.
            var common = CompileCommon(compiler, ns, mod, loaded.Where(assembly => !References(assembly, sdk)), logger);
            var shared = common is null ? null : MetadataReference.CreateFromImage(common);
            if (shared is not null)
                references.Add(shared);
            var image = ModCompiler.Compile($"{ns}.{side}", side, [LuaModSource.Mod(ns, side, mod.Declared)], references, logger);
            var declarations = common is null ? null : compiler.Load(common, shared);
            var entry = compiler.Load(image);

            _built.Add(id, mod);
            logger.LogInformation("Built the Lua mod {Id}: common.lua ran in {Ran:F0} ms, its build took {Built:F0} ms", id,
                ran.TotalMilliseconds, (System.Diagnostics.Stopwatch.GetElapsedTime(started) - ran).TotalMilliseconds);
            return (entry, declarations);
        }
        catch
        {
            mod.Dispose();
            throw;
        }
    }

    /// <summary>Load only the common schema for a peer that does not run the mod's side script.</summary>
    public static Assembly LoadCommon(string id, string folder, IReadOnlyList<Assembly> sdk, ILogger logger)
    {
        var compiler = new ModCompiler(AssemblyLoadContext.GetLoadContext(sdk[0])!);
        using var mod = new LuaMod(id, folder, LuaTypes.OfTheSdk(sdk, []), logger);
        mod.Declare();
        var image = CompileCommon(compiler, NamespaceOf(id), mod, sdk, logger)
            ?? throw new ModBuildException($"{id} declared no common types");
        return compiler.Load(image);
    }

    private static string NamespaceOf(string id)
        => string.Concat(id.Select(c => char.IsLetterOrDigit(c) || c == '.' ? c : '_'));

    private static byte[]? CompileCommon(ModCompiler compiler, string ns, LuaMod mod, IEnumerable<Assembly> shared, ILogger logger)
        => mod.Declared.Count == 0 ? null : ModCompiler.Compile($"{ns}.Common", "Common", [LuaModSource.Types(ns, mod.Declared)],
            compiler.ReferencesOf([typeof(LuaMods).Assembly, .. shared]), logger);

    /// <summary>Once a mod's assemblies are loaded, in whatever language it is: each type a script declared gets its C# one.</summary>
    public void Bind(string id, IReadOnlyCollection<Assembly> assemblies)
    {
        Include(assemblies);
        _loaded[id] = new LuaTypes(assemblies);
        if (!_built.TryGetValue(id, out var mod))
            return;

        var types = assemblies.SelectMany(assembly => assembly.GetExportedTypes()).ToLookup(type => type.Name, StringComparer.Ordinal);
        foreach (var declared in mod.Declared)
            declared.Type = types[declared.Name].Single();
        foreach (var shape in mod.Declared.OfType<LuaShape>())
            mod.Bind(shape);
    }

    /// <summary>Every networked event of the SDK's and of the mods', once all of them are loaded.</summary>
    internal IEnumerable<Type> GameEvents()
    {
        var sdk = typeof(INetworkedEvent).Assembly;
        return _assemblies
            .Where(assembly => assembly == sdk || assembly.GetReferencedAssemblies().Any(reference => reference.Name == sdk.GetName().Name))
            .SelectMany(AllTypes)
            .Where(type => type is { IsValueType: true, IsGenericTypeDefinition: false } && type.IsAssignableTo(typeof(INetworkedEvent)));
    }

    private static IEnumerable<Type> AllTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.OfType<Type>();
        }
    }

    private static bool References(Assembly assembly, IReadOnlyList<Assembly> any)
        => assembly.GetReferencedAssemblies().Any(reference => any.Any(one => one.GetName().Name == reference.Name));
}
