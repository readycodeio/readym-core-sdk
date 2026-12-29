using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.Extensions.Logging;
using ReadyM.SDK.Events;

namespace ReadyM.SDK.Lua;

/// <summary>
/// Builds a mod's Lua files into the assemblies its loader then loads as any mod's: runs common.lua, writes
/// the types it declared as C#, and compiles them, and the mod's entry, with the SDK's generators.
/// </summary>
public static class LuaMods
{
    // The built assembly finds its script here by the mod's id: it is created by the loader, which knows nothing of Lua
    private static readonly ConcurrentDictionary<string, LuaMod> Built = new(StringComparer.Ordinal);

    // Every mod's public types by its id, for a script that requires it
    private static readonly ConcurrentDictionary<string, LuaTypes> Loaded = new(StringComparer.Ordinal);

    public static LuaMod Of(string id) => Built[id];

    internal static LuaTypes? TypesOf(string id) => Loaded.GetValueOrDefault(id);

    /// <summary>
    /// Builds the mod in the folder, if it is a Lua one. sdk: the assemblies this side's mods are written against;
    /// loaded: the mods loaded before it, whose types it may name.
    /// </summary>
    /// <param name="side">Server or Client, as SdkRuntime says it.</param>
    /// <exception cref="ModBuildException">What it declared does not compile.</exception>
    public static bool Build(
        string id, string folder, string side, IReadOnlyList<Assembly> sdk, IReadOnlyList<Assembly> loaded, ILogger logger)
    {
        if (!File.Exists(Path.Combine(folder, "common.lua")) && !File.Exists(Path.Combine(folder, side.ToLowerInvariant() + ".lua")))
            return false;

        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        LuaMembers.AddFrom(LuaTypes.WithReferences([.. sdk, .. loaded]));
        var mod = new LuaMod(id, folder, LuaTypes.OfTheSdk(sdk, loaded), logger);
        mod.Declare();
        var ran = System.Diagnostics.Stopwatch.GetElapsedTime(started);

        var ns = string.Concat(id.Select(c => char.IsLetterOrDigit(c) || c == '.' ? c : '_'));
        var context = AssemblyLoadContext.GetLoadContext(sdk[0])!;
        var core = new[] { typeof(LuaMods).Assembly };
        var common = Path.Combine(folder, ns + ".Common.dll");
        var references = ModCompiler.ReferencesOf(context, [.. core, .. sdk, .. loaded]);

        if (mod.Declared.Count > 0)
        {
            // Built alike on both sides, so without either's half of the SDK
            var both = loaded.Where(assembly => !References(assembly, sdk)).ToList();
            ModCompiler.Compile(common, "Common", [LuaModSource.Types(ns, mod.Declared)], ModCompiler.ReferencesOf(context, [.. core, .. both]), logger);
            references.Add(common);
        }
        else
        {
            // What an earlier version declared would load with the mod
            File.Delete(common);
        }

        ModCompiler.Compile(Path.Combine(folder, $"{ns}.{side}.dll"), side, [LuaModSource.Mod(ns, id, side, mod.Declared.FirstOrDefault())], references, logger);

        Built[id] = mod;
        logger.LogInformation("Built the Lua mod {Id}: common.lua ran in {Ran:F0} ms, its build took {Built:F0} ms", id,
            ran.TotalMilliseconds, (System.Diagnostics.Stopwatch.GetElapsedTime(started) - ran).TotalMilliseconds);
        return true;
    }

    /// <summary>Once a mod's assemblies are loaded, in whatever language it is: each type a script declared gets its C# one.</summary>
    public static void Bind(string id, IReadOnlyCollection<Assembly> assemblies)
    {
        Loaded[id] = new LuaTypes(assemblies);
        if (!Built.TryGetValue(id, out var mod))
            return;

        LuaMembers.AddFrom(assemblies);
        var types = assemblies.SelectMany(assembly => assembly.GetExportedTypes()).ToLookup(type => type.Name, StringComparer.Ordinal);
        foreach (var declared in mod.Declared)
            declared.Type = types[declared.Name].Single();
        foreach (var shape in mod.Declared.OfType<LuaShape>())
            mod.Bind(shape);
    }

    /// <summary>Every networked event of the SDK's and of the mods', once all of them are loaded.</summary>
    internal static IEnumerable<Type> NetworkedEvents()
    {
        var sdk = typeof(INetworkedEvent).Assembly;
        return AssemblyLoadContext.GetLoadContext(typeof(LuaMods).Assembly)!.Assemblies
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
