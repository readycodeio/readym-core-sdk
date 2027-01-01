using System.Reflection;
using System.Runtime.CompilerServices;
using Neo.IronLua;
using ReadyM.SDK.Services;

namespace ReadyM.SDK.Lua;

/// <summary>
/// Look up declared members first, then extensions and generated list or dictionary accessors.
/// For example, Items groups ItemsCount and GetItems. An unknown name is an error.
/// </summary>
internal sealed class LuaMembers
{
    private const BindingFlags Own = BindingFlags.Public | BindingFlags.Instance;

    private readonly LuaBindings _bindings;
    private readonly Dictionary<string, IReadOnlyList<MethodInfo>> _methods = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MemberInfo?> _values = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyList<MethodInfo>> _addedMethods = new(StringComparer.Ordinal);

    // An interface's too, which a class may implement without showing it
    private readonly Type[] _types;

    internal LuaMembers(LuaBindings bindings, Type type) => (_bindings, Type, _types) = (bindings, type, [type, .. type.GetInterfaces()]);

    public Type Type { get; }

    public object? Get(object target, string name)
    {
        switch (Value(name))
        {
            case PropertyInfo property:
                return _bindings.ToLua(property.GetValue(target, BindingFlags.DoNotWrapExceptions, null, null, null), property.PropertyType);
            case FieldInfo field:
                return _bindings.ToLua(field.GetValue(target), field.FieldType);
            case EventInfo raised:
                return new LuaEventOf(target, raised);
        }

        if (AddedMethods("get_" + name) is [var getter, ..])
            return _bindings.CallClr(name, [getter], null, [target])[0];
        if (List(target, name) is { } list)
            return list;
        if (Methods(name).Count > 0 || AddedMethods(name).Count > 0)
            return new LuaBoundMethod(_bindings, Type, name, []);

        if (_bindings.Shapes.TryGetValue(Type, out var shape) && shape.Members.TryGetValue(name, out var function))
            return function;
        throw Missing(name);
    }

    public void Set(object target, string name, object? value)
    {
        var member = Value(name);
        if (member is null)
        {
            if (AddedMethods("set_" + name) is { Count: > 0 } setters)
                _bindings.CallClr(name, setters, null, [target, value]);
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

        _bindings.Set(target, member, value);
    }

    public object? Call(object target, string name, object?[] arguments, Type[]? types = null)
    {
        if (Methods(name) is { Count: > 0 } own)
            return LuaBindings.Results(_bindings.CallClr(Shown(name), own, target, arguments, types: types));
        if (AddedMethods(name) is { Count: > 0 } added)
            return LuaBindings.Results(_bindings.CallClr(Shown(name), added, null, arguments, target, types));
        if (types is { Length: > 0 })
            throw Missing(name);
        if (_bindings.Shapes.TryGetValue(Type, out var shape) && shape.Members.TryGetValue(name, out var function))
            return _bindings.Invoke(function, [new LuaObject(_bindings, target), .. arguments]);
        var held = Get(target, name);
        return Neo.IronLua.Lua.RtInvokeable(held)
            ? Neo.IronLua.Lua.RtInvoke(held, [.. arguments.Select(arg => LuaArgument.ByReference(arg))])
            : throw new InvalidOperationException($"{Shown(name)} is no method");
    }

    /// <summary>The members to choose from in a message, without what the compiler writes.</summary>
    public IEnumerable<string> Names => Type.GetMembers(Own).Where(member => member is not MethodInfo { IsSpecialName: true }).Select(member => member.Name)
        .Concat(_bindings.Extensions.Where(Fits).Select(method => method.Name.StartsWith("get_", StringComparison.Ordinal) ? method.Name[4..] : method.Name))
        .SelectMany(name => name.EndsWith("Count", StringComparison.Ordinal) && name.Length > 5 ? new[] { name, name[..^5] } : [name])
        .Where(name => name is not ("GetType" or "Equals" or "GetHashCode" or "ToString" or ".ctor") && !name.StartsWith("set_", StringComparison.Ordinal));

    private object? List(object target, string name)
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

    private MemberInfo? Value(string name)
    {
        if (!_values.TryGetValue(name, out var value))
            _values[name] = value = _types.Select(type => (MemberInfo?)type.GetProperty(name, Own)
                ?? (MemberInfo?)type.GetField(name, Own) ?? type.GetEvent(name, Own)).FirstOrDefault(member => member is not null);
        return value;
    }

    private IReadOnlyList<MethodInfo> Methods(string name)
    {
        if (!_methods.TryGetValue(name, out var methods))
            _methods[name] = methods = [.. _types.SelectMany(type => type.GetMethods(Own))
                .Where(method => method.Name == name && !method.IsSpecialName).DistinctBy(method => method.ToString())];
        return methods;
    }

    internal IReadOnlyList<MethodInfo> AddedMethods(string name)
    {
        if (!_addedMethods.TryGetValue(name, out var methods))
            _addedMethods[name] = methods = [.. _bindings.Extensions.Where(method => method.Name == name && Fits(method))];
        return methods;
    }

    private bool Fits(MethodInfo method)
    {
        var first = LuaBindings.Bare(method.GetParameters()[0].ParameterType);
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
    internal static bool IsAdded(MethodInfo method)
        => method.IsDefined(typeof(ExtensionAttribute))
            || method.GetParameters().Length is var count
                && (method.Name.StartsWith("get_", StringComparison.Ordinal) && count == 1 || method.Name.StartsWith("set_", StringComparison.Ordinal) && count == 2);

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
public static class LuaAdditions
{
    public static bool Has(this Enum value, Enum flag) => value.HasFlag(flag);

    // Script services share a CLR type. Their service key identifies each declaration.
    public static void Enable(this IServices services, LuaTable service)
        => Board(services).Request(LuaService.KeyOf(service), true);

    public static void Disable(this IServices services, LuaTable service)
        => Board(services).Request(LuaService.KeyOf(service), false);

    public static bool IsEnabled(this IServices services, LuaTable service)
        => Board(services).IsEnabled(LuaService.KeyOf(service));

    private static ServiceSwitchboard Board(IServices services) => services as ServiceSwitchboard
        ?? throw new InvalidOperationException("Script services require the SDK service switchboard.");
}
