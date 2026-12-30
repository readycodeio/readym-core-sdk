using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using Neo.IronLua;
using ReadyM.SDK.Archetypes;

namespace ReadyM.SDK.Lua;

/// <summary>
/// Look up declared members first, then extensions and generated list or dictionary accessors.
/// For example, Items groups ItemsCount and GetItems. An unknown name is an error.
/// </summary>
internal sealed class LuaMembers
{
    private const BindingFlags Own = BindingFlags.Public | BindingFlags.Instance;

    private static readonly ConcurrentDictionary<Type, LuaMembers> All = new();

    private static readonly ConcurrentDictionary<Type, LuaShape> Shapes = new();

    internal static Action Bind(LuaShape shape)
    {
        var type = shape.Type!;
        var hooks = new List<(FieldInfo Field, Delegate Handler)>();
        foreach (var name in new[] { "OnCreated", "OnDeleted" })
        {
            if (type.GetField("Lua" + name, BindingFlags.NonPublic | BindingFlags.Static) is { } field)
                hooks.Add((field, LuaDelegates.Create(field.FieldType, shape.Members[name])));
        }
        Shapes[type] = shape;
        foreach (var (field, handler) in hooks)
            field.SetValue(null, handler);
        return () =>
        {
            if (Shapes.TryRemove(new KeyValuePair<Type, LuaShape>(type, shape)))
                foreach (var (field, _) in hooks)
                    field.SetValue(null, null);
        };
    }

    // Of the SDK's and the mods', for as long as the process lives
    private static readonly ConcurrentDictionary<Assembly, IReadOnlyList<MethodInfo>> Added = new()
    {
        [typeof(LuaMembers).Assembly] = [typeof(LuaAdditions).GetMethod(nameof(LuaAdditions.Has))!],
    };

    private readonly ConcurrentDictionary<string, IReadOnlyList<MethodInfo>> _methods = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, MemberInfo?> _values = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, IReadOnlyList<MethodInfo>> _addedMethods = new(StringComparer.Ordinal);

    // An interface's too, which a class may implement without showing it
    private readonly Type[] _types;

    private LuaMembers(Type type) => (Type, _types) = (type, [type, .. type.GetInterfaces()]);

    public Type Type { get; }

    internal EventInfo? Event(string name) => Value(name) as EventInfo;

    public static LuaMembers Of(Type type) => All.GetOrAdd(type, one => new LuaMembers(one));

    /// <summary>What the assembly's static classes add to other types. A type looked at before is looked at again.</summary>
    public static void AddFrom(IEnumerable<Assembly> assemblies)
    {
        foreach (var assembly in assemblies)
            Added.GetOrAdd(assembly, static one =>
                [.. one.GetExportedTypes().Where(type => type is { IsAbstract: true, IsSealed: true, IsGenericTypeDefinition: false })
                    .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)).Where(IsAdded)]);
        All.Clear();
    }

    public object? Get(object target, string name)
    {
        switch (Value(name))
        {
            case PropertyInfo property:
                return LuaValues.ToLua(property.GetValue(target, BindingFlags.DoNotWrapExceptions, null, null, null));
            case FieldInfo field:
                return LuaValues.ToLua(field.GetValue(target));
            case EventInfo raised:
                return new LuaObject(new LuaEventOf(target, raised));
        }

        if (AddedMethods("get_" + name) is [var getter, ..])
            return LuaValues.ToLua(LuaCall.Invoke(name, [getter], null, [target])[0]);
        if (List(target, name) is { } list)
            return list;
        if (Methods(name).Count > 0 || AddedMethods(name).Count > 0)
            return new LuaBoundMethod(target, name, []);

        if (Shapes.TryGetValue(Type, out var shape) && shape.Members.TryGetValue(name, out var function))
            return new Func<object?[], object?>(args => LuaDelegates.Invoke(function, [target, .. args]));
        throw Missing(name);
    }

    public void Set(object target, string name, object? value)
    {
        var member = Value(name);
        if (member is null)
        {
            if (AddedMethods("set_" + name) is { Count: > 0 } setters)
                LuaCall.Invoke(name, setters, null, [target, value]);
            else
                throw AddedMethods("get_" + name).Count > 0 || List(target, name) is not null
                    ? new InvalidOperationException($"{Type.Name}.{name} cannot be assigned")
                    : Missing(name);
            return;
        }

        var setter = (member as PropertyInfo)?.SetMethod;
        if (member is not FieldInfo { IsInitOnly: false } && (setter is not { IsPublic: true } || IsInitOnly(setter)))
            throw new InvalidOperationException($"{Type.Name}.{name} is read only");

        // A struct a script holds is a copy, and so is one it reads off an object: what is written there is lost. A setter
        // that is readonly writes elsewhere, as a shape's does to its entity
        if (Type.IsValueType && !IsReadOnly(setter))
            throw new InvalidOperationException($"This {Type.Name} is a copy, so setting {name} on it would change nothing: assign a whole new {Type.Name}");

        LuaValues.Set(target, member, value);
    }

    public object? Call(object target, string name, object?[] arguments, Type[]? types = null, bool readOutputs = false, LuaMod? owner = null)
    {
        if (target is ILuaEntities entities && name == nameof(ILuaEntities.Query))
        {
            if (arguments.Length != 0)
                throw new ArgumentException("Use entities.Query[Shape]()");
            return types is { Length: > 0 } && types.All(shape => shape.IsAssignableTo(typeof(IArchetypeQueryable)))
                ? new LuaQuery(entities, types, null, null)
                : throw new ArgumentException("Query takes entity shapes in brackets");
        }

        if (Methods(name) is { Count: > 0 } own)
            return LuaCall.ToLua(LuaCall.Invoke(Shown(name), own, target, arguments, types: types, readOutputs: readOutputs, owner: owner));
        if (AddedMethods(name) is { Count: > 0 } added)
            return LuaCall.ToLua(LuaCall.Invoke(Shown(name), added, null, arguments, target, types, readOutputs));
        if (types is { Length: > 0 })
            throw Missing(name);
        if (Shapes.TryGetValue(Type, out var shape) && shape.Members.TryGetValue(name, out var function))
            return LuaDelegates.Invoke(function, [target, .. arguments]);
        var held = Get(target, name);
        return Neo.IronLua.Lua.RtInvokeable(held)
            ? Neo.IronLua.Lua.RtInvoke(held, arguments)
            : throw new InvalidOperationException($"{Shown(name)} is no method");
    }

    public ILuaMethod ResolveMethod(object target, string name, Type[] types)
        => Methods(name) is { Count: > 0 } own
            ? LuaCall.Resolve(Shown(name), target, own, types)
            : throw Missing(name);

    /// <summary>The members to choose from in a message, without what the compiler writes.</summary>
    public IEnumerable<string> Names => Type.GetMembers(Own).Where(member => member is not MethodInfo { IsSpecialName: true }).Select(member => member.Name)
        .Concat(Added.Values.SelectMany(methods => methods).Where(Fits).Select(method => method.Name.StartsWith("get_", StringComparison.Ordinal) ? method.Name[4..] : method.Name))
        .SelectMany(name => name.EndsWith("Count", StringComparison.Ordinal) && name.Length > 5 ? new[] { name, name[..^5] } : [name])
        .Where(name => name is not ("GetType" or "Equals" or "GetHashCode" or "ToString" or ".ctor") && !name.StartsWith("set_", StringComparison.Ordinal));

    private LuaTable? List(object target, string name)
    {
        var counted = Value(name + "Count") is PropertyInfo || AddedMethods("get_" + name + "Count").Count > 0;
        if (!counted)
            return null;

        if (Has($"TryGet{name}Value"))
            return new LuaDictionary(this, target, name, tryGet: true);
        if (Has($"Contains{name}Key") && Has("Get" + name))
            return new LuaDictionary(this, target, name, tryGet: false);
        return Has("Get" + name) ? new LuaList(new ShapeItems(this, target, name)) : null;

        bool Has(string method) => Methods(method).Count > 0 || AddedMethods(method).Count > 0;
    }

    private MemberInfo? Value(string name) => _values.GetOrAdd(name, one =>
        _types.Select(type => (MemberInfo?)type.GetProperty(one, Own) ?? (MemberInfo?)type.GetField(one, Own) ?? type.GetEvent(one, Own)).FirstOrDefault(member => member is not null));

    private IReadOnlyList<MethodInfo> Methods(string name) => _methods.GetOrAdd(name, one =>
        [.. _types.SelectMany(type => type.GetMethods(Own)).Where(method => method.Name == one && !method.IsSpecialName).DistinctBy(method => method.ToString())]);

    internal IReadOnlyList<MethodInfo> AddedMethods(string name) => _addedMethods.GetOrAdd(name, one =>
        [.. Added.Values.SelectMany(methods => methods).Where(method => method.Name == one && Fits(method))]);

    private bool Fits(MethodInfo method)
    {
        var first = LuaValues.Bare(method.GetParameters()[0].ParameterType);
        if (!first.IsGenericParameter)
            return first.IsAssignableFrom(Type);

        try
        {
            return method.GetGenericArguments().Length == 1 && method.MakeGenericMethod(Type) is not null;
        }
        catch (ArgumentException)
        {
            // The type breaks a constraint, so the method is not for it
            return false;
        }
    }

    // An extension method, or the half of an extension property the compiler writes beside it
    private static bool IsAdded(MethodInfo method)
        => method.IsDefined(typeof(ExtensionAttribute))
            || method.GetParameters().Length is var count
                && (method.Name.StartsWith("get_", StringComparison.Ordinal) && count == 1 || method.Name.StartsWith("set_", StringComparison.Ordinal) && count == 2);

    internal static bool CanWriteShapeProperty(PropertyInfo property)
        => property.SetMethod is { IsPublic: true } setter && !IsInitOnly(setter) && IsReadOnly(setter);

    private static bool IsReadOnly(MethodInfo? setter)
        => setter is not null && (setter.IsDefined(typeof(IsReadOnlyAttribute)) || setter.DeclaringType!.IsDefined(typeof(IsReadOnlyAttribute)));

    private static bool IsInitOnly(MethodInfo setter)
        => setter.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit));

    private string Shown(string name) => $"{Type.Name}.{name}";

    private MissingMemberException Missing(string name) => new($"{Type.Name} has no {name}{LuaNames.Closest(name, Names)}");
}

/// <summary>An event of a C# object, for a script to listen to.</summary>
internal sealed record LuaEventOf(object Target, EventInfo Raised);

/// <summary>What a script has on C#'s own types that C# writes with an operator.</summary>
internal static class LuaAdditions
{
    public static bool Has(this Enum value, Enum flag) => value.HasFlag(flag);
}
