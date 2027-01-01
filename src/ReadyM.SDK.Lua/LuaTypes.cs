using System.ComponentModel;
using System.Numerics;
using System.Reflection;
using ReadyM.SDK.Attributes;

namespace ReadyM.SDK.Lua;

/// <summary>
/// Public types by the name a script has for them: an interface's is without its I. Attributes are left out, and what
/// editors do not show either.
/// </summary>
internal sealed class LuaTypes
{
    // Of .NET's own only what the SDK's members take and give
    private static readonly Type[] DotNet =
        [typeof(Vector2), typeof(Vector3), typeof(Vector4), typeof(Quaternion), typeof(TimeSpan), typeof(DateTime), typeof(Guid)];

    private readonly ILookup<string, Type> _byName;

    private readonly Dictionary<string, (Type Service, Type Catalog)> _catalogs = new(StringComparer.Ordinal);

    public LuaTypes(IEnumerable<Assembly> assemblies) : this(assemblies.SelectMany(Shown))
    {
    }

    private LuaTypes(IEnumerable<Type> types)
    {
        _byName = types.Distinct().ToLookup(NameOf, StringComparer.Ordinal);
        // IItems and the static Items catalog share a Lua name. Keep the pair local to this SDK.
        foreach (var group in _byName.Where(group => group.Count() == 2))
        {
            var service = group.FirstOrDefault(type => type.IsInterface && type.Name == "I" + group.Key);
            var catalog = group.FirstOrDefault(type => type.IsAbstract && type.IsSealed);
            if (service != null && catalog != null)
                _catalogs.Add(group.Key, (service, catalog));
        }
    }

    public IEnumerable<string> Names => _byName.Select(types => types.Key);

    /// <summary>What every script finds: ReadyM's SDK, the game's, and what both are made of.</summary>
    public static LuaTypes OfTheSdk(IEnumerable<Assembly> sdk, IEnumerable<Assembly> loaded)
    {
        var roots = WithReferences([.. sdk, .. loaded.Where(assembly => assembly.IsDefined(typeof(GameSdkAttribute)))]);
        // Game interfaces can take enums from the host without exposing the entire host as globals.
        var enums = roots.Where(a => a.IsDefined(typeof(GameSdkAttribute))).SelectMany(Shown)
            .Where(type => type.IsInterface).SelectMany(type => type.GetMethods())
            .SelectMany(method => method.GetParameters()).Select(parameter => parameter.ParameterType)
            .Where(type => type.IsEnum && type.IsVisible);
        return new LuaTypes(roots.SelectMany(Shown).Concat(enums).Concat(DotNet));
    }

    /// <exception cref="InvalidOperationException">Two types have the name.</exception>
    public LuaTypeTable? Find(string name, LuaBindings bindings) => _byName[name].ToList() switch
    {
        [] => null,
        [var one] => bindings.TypeTable(one),
        _ when _catalogs.TryGetValue(name, out var pair) => bindings.TypeTable(pair.Service, pair.Catalog),
        var several => throw new InvalidOperationException($"{name} is the name of {string.Join(" and of ", several.Select(type => type.FullName))}"),
    };

    /// <summary>ReadyM's own among all the roots reference, but not what builds mods or runs Lua.</summary>
    internal static IReadOnlyCollection<Assembly> WithReferences(IEnumerable<Assembly> roots)
    {
        var context = System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(typeof(LuaTypes).Assembly)!;
        var found = new Dictionary<string, Assembly>(StringComparer.Ordinal);
        var pending = new Queue<Assembly>(roots);
        while (pending.TryDequeue(out var assembly))
        {
            if (!found.TryAdd(assembly.GetName().Name!, assembly))
                continue;

            foreach (var reference in assembly.GetReferencedAssemblies()
                         .Where(name => name.Name!.StartsWith("ReadyM.", StringComparison.Ordinal) && name.Name is not ("ReadyM.SDK.Lua" or "ReadyM.Api.Generators")))
                pending.Enqueue(context.LoadFromAssemblyName(reference));
        }

        return found.Values;
    }

    private static IEnumerable<Type> Shown(Assembly assembly) => assembly.GetExportedTypes()
        .Where(type => type is { IsNested: false, IsGenericTypeDefinition: false } && !type.IsSubclassOf(typeof(Attribute))
            // Extension containers contribute members through LuaMembers, not a second global name.
            && !type.IsDefined(typeof(System.Runtime.CompilerServices.ExtensionAttribute))
            && type.GetCustomAttribute<EditorBrowsableAttribute>()?.State != EditorBrowsableState.Never);

    private static string NameOf(Type type)
        => type is { IsInterface: true, Name: ['I', >= 'A' and <= 'Z', ..] } ? type.Name[1..] : type.Name;
}
