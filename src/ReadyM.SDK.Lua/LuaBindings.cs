using System.Reflection;
using System.Runtime.CompilerServices;

namespace ReadyM.SDK.Lua;

/// <summary>One script's CLR adapters and mutable Lua type tokens. Only the loader's shape definitions are shared.</summary>
internal sealed partial class LuaBindings
{
    private readonly Neo.IronLua.Lua? _runtime;
    private readonly LuaMods _mods;
    private readonly Dictionary<Type, LuaMembers> _members = [];
    private readonly Dictionary<(Type Type, Type? Catalog), LuaTypeTable> _tokens = [];
    private readonly HashSet<Assembly> _scanned = [];
    private readonly List<MethodInfo> _extensions = [];

    internal LuaBindings(Neo.IronLua.Lua? runtime, LuaMods mods)
    {
        _runtime = runtime;
        _mods = mods;
        AddMethods(typeof(LuaAdditions).GetMethods(BindingFlags.Public | BindingFlags.Static));
    }

    internal IReadOnlyDictionary<Type, LuaShape> Shapes => _mods.Shapes;
    internal IReadOnlyList<MethodInfo> Extensions => _extensions;

    internal LuaMembers Members(Type type) => _members.TryGetValue(type, out var members)
        ? members : _members[type] = new LuaMembers(this, type);

    internal LuaTypeTable TypeTable(Type type, Type? catalog = null) => _tokens.TryGetValue((type, catalog), out var token)
        ? token : _tokens[(type, catalog)] = new LuaTypeTable(this, type, catalog);

    internal void AddFrom(IEnumerable<Assembly> assemblies)
    {
        foreach (var assembly in assemblies)
        {
            if (assembly == typeof(LuaBindings).Assembly || !_scanned.Add(assembly))
                continue;
            AddMethods(assembly.GetExportedTypes()
                .Where(type => type is { IsAbstract: true, IsSealed: true, IsGenericTypeDefinition: false })
                .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
                .Where(LuaMembers.IsAdded));
        }
    }

    private void AddMethods(IEnumerable<MethodInfo> methods)
    {
        foreach (var method in methods)
        {
            _extensions.Add(method);
            if (method.IsDefined(typeof(ExtensionAttribute)))
                _runtime?.RegisterMethodExtension(method);
        }
        _members.Clear();
    }
}
