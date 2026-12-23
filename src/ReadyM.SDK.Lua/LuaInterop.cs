using System.Collections;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using Neo.IronLua;

namespace ReadyM.SDK.Lua;

/// <summary>A value a script passes to C#, as the type the parameter has.</summary>
internal static class LuaConvert
{
    /// <summary>How far the value is from the type: 0 when it is one, more for each kind of conversion, null for none.</summary>
    public static int? Convert(object? value, Type target, LuaMod mod, out object? converted)
    {
        converted = value;
        var type = Nullable.GetUnderlyingType(target) ?? target;
        if (value is null)
            return type != target || !target.IsValueType ? 0 : null;
        if (type.IsInstanceOfType(value))
            return 0;

        if (typeof(Delegate).IsAssignableFrom(type) && Neo.IronLua.Lua.RtInvokeable(value))
        {
            converted = LuaDelegates.Create(type, value, mod);
            return 1;
        }

        if (IsNumber(value) && (IsNumber(type) || type.IsEnum))
            return Number(value, type, out converted);

        // A C# value that converts by itself, as an area does to a scope
        if (ImplicitConversion(value.GetType(), type) is { } conversion)
        {
            converted = conversion.Invoke(null, BindingFlags.DoNotWrapExceptions, null, [value], null);
            return 2;
        }

        return null;
    }

    private static int? Number(object value, Type type, out object? converted)
    {
        converted = null;
        var whole = type.IsEnum || type != typeof(float) && type != typeof(double) && type != typeof(decimal);
        if (whole && value is float or double && System.Convert.ToDouble(value, CultureInfo.InvariantCulture) % 1 != 0)
            return null;

        try
        {
            var number = System.Convert.ChangeType(value, type.IsEnum ? Enum.GetUnderlyingType(type) : type, CultureInfo.InvariantCulture);
            converted = type.IsEnum ? Enum.ToObject(type, number) : number;
            return whole == value is not (float or double) ? 1 : 2;
        }
        catch (OverflowException)
        {
            return null;
        }
    }

    private static bool IsNumber(object value) => IsNumber(value.GetType());

    private static bool IsNumber(Type type)
        => !type.IsEnum && Type.GetTypeCode(type) is >= TypeCode.SByte and <= TypeCode.Decimal;

    private static MethodInfo? ImplicitConversion(Type from, Type to)
        => from.GetMethods(BindingFlags.Public | BindingFlags.Static).Concat(to.GetMethods(BindingFlags.Public | BindingFlags.Static))
            .FirstOrDefault(method => method.Name == "op_Implicit" && method.ReturnType == to && method.GetParameters()[0].ParameterType == from);
}

/// <summary>A script's function as a delegate of any type. It gets as many of the arguments as it names.</summary>
internal static class LuaDelegates
{
    public static Delegate Create(Type type, object function, LuaMod mod)
    {
        var signature = type.GetMethod("Invoke")!;
        var parameters = signature.GetParameters().Select(parameter => Expression.Parameter(parameter.ParameterType, parameter.Name)).ToList();
        if (parameters.FirstOrDefault(parameter => parameter.IsByRef || parameter.Type.IsByRefLike) is { } refused)
            throw new ArgumentException($"A Lua function cannot be a {type.Name}: its {refused.Name} is a reference");

        var result = Expression.Call(
            typeof(LuaDelegates).GetMethod(nameof(Call), BindingFlags.NonPublic | BindingFlags.Static)!,
            Expression.Constant(function), Expression.Constant(signature.ReturnType), Expression.Constant(mod),
            Expression.NewArrayInit(typeof(object), parameters.Select(parameter => Expression.Convert(parameter, typeof(object)))));
        return Expression.Lambda(type, signature.ReturnType == typeof(void) ? result : Expression.Convert(result, signature.ReturnType), parameters).Compile();
    }

    private static object? Call(object function, Type returns, LuaMod mod, object?[] arguments)
    {
        var result = Invoke(function, arguments);
        if (returns == typeof(void))
            return null;

        return LuaConvert.Convert(result, returns, mod, out var converted) is not null
            ? converted
            : throw new InvalidCastException($"The function has to return a {returns.Name}, and returned {result ?? "nil"}");
    }

    /// <summary>The function's first result.</summary>
    public static object? Invoke(object function, object?[] arguments)
    {
        if (function is Delegate named)
        {
            var parameters = named.GetType().GetMethod("Invoke")!.GetParameters();
            if (parameters.Length < arguments.Length && !parameters.Any(parameter => parameter.ParameterType == typeof(object[])))
                arguments = arguments[..parameters.Length];
        }

        return new LuaResult(Neo.IronLua.Lua.RtInvoke(function, arguments))[0];
    }
}

/// <summary>
/// A C# method with its type arguments given, for a method Lua cannot name them on. A type argument may be left out when
/// an argument of the call has that type.
/// </summary>
internal sealed class LuaGenericMethod
{
    private readonly object _instance;
    private readonly string _name;
    private readonly Type[] _types;
    private readonly List<MethodInfo> _overloads;
    private readonly LuaMod _mod;

    public LuaGenericMethod(object instance, string name, Type[] types, LuaMod mod)
    {
        (_instance, _name, _types, _mod) = (instance, name, types, mod);
        var type = instance.GetType();

        // An interface's own when the class implements it explicitly, or does not show it
        _overloads = type.GetMethods().Concat(type.GetInterfaces().SelectMany(one => one.GetMethods()))
            .Where(method => method.Name == name && !method.IsStatic
                && (method.IsGenericMethodDefinition ? method.GetGenericArguments().Length >= types.Length : types.Length == 0))
            .DistinctBy(method => method.ToString())
            .ToList();
        if (_overloads.Count == 0)
            throw new ArgumentException($"{name} has no form that takes {types.Length} type(s)");
    }

    /// <summary>The method's result, then its out parameters.</summary>
    public LuaResult Call(params object?[] arguments)
    {
        (int Distance, MethodInfo Method, object?[] Arguments)? best = null;
        string? refusal = null;
        foreach (var overload in _overloads)
        {
            if (Match(overload, arguments, ref refusal) is { } match && (best is null || match.Distance < best.Value.Distance))
                best = match;
        }

        if (best is not var (_, method, passed))
            throw new ArgumentException($"{_name}{Shown(_types)} takes no ({string.Join(", ", arguments.Select(one => one?.GetType().Name ?? "nil"))})"
                + (refusal is null ? "" : $": {refusal}"));

        var result = method.Invoke(_instance, BindingFlags.DoNotWrapExceptions, null, passed, null);
        var outs = method.GetParameters().Where(parameter => parameter.IsOut).Select(parameter => passed[parameter.Position]);
        return new LuaResult(method.ReturnType == typeof(void) ? [.. outs] : [result, .. outs]);
    }

    private (int Distance, MethodInfo Method, object?[] Arguments)? Match(MethodInfo overload, object?[] arguments, ref string? refusal)
    {
        var parameters = overload.GetParameters();
        var given = parameters.Where(parameter => !parameter.IsOut).ToList();
        if (arguments.Length > given.Count || given.Skip(arguments.Length).Any(parameter => !parameter.HasDefaultValue))
            return null;

        if (overload.IsGenericMethodDefinition)
        {
            var types = overload.GetGenericArguments();
            for (var i = _types.Length; i < types.Length; i++)
            {
                var named = given.FindIndex(parameter => (parameter.ParameterType.IsByRef ? parameter.ParameterType.GetElementType() : parameter.ParameterType) == overload.GetGenericArguments()[i]);
                if (named < 0 || named >= arguments.Length || arguments[named] is not { } value)
                    return null;
                types[i] = value.GetType();
            }

            _types.CopyTo(types, 0);
            try
            {
                overload = overload.MakeGenericMethod(types);
            }
            catch (ArgumentException ex)
            {
                // The type breaks one of the method's constraints, which the runtime's message names
                refusal = ex.InnerException?.Message ?? ex.Message;
                return null;
            }

            parameters = overload.GetParameters();
        }

        if (overload.ReturnType.IsByRefLike)
        {
            refusal = $"it returns a {overload.ReturnType.Name}, which a script cannot hold";
            return null;
        }

        var passed = new object?[parameters.Length];
        var distance = 0;
        var next = 0;
        foreach (var parameter in parameters.Where(parameter => !parameter.IsOut))
        {
            if (next >= arguments.Length)
            {
                passed[parameter.Position] = parameter.DefaultValue;
                continue;
            }

            var type = parameter.ParameterType.IsByRef ? parameter.ParameterType.GetElementType()! : parameter.ParameterType;
            if (LuaConvert.Convert(arguments[next++], type, _mod, out passed[parameter.Position]) is not { } one)
                return null;
            distance += one;
        }

        return (distance, overload, passed);
    }

    private static string Shown(Type[] types) => types.Length == 0 ? "" : $"<{string.Join(", ", types.Select(type => type.Name))}>";
}

/// <summary>
/// A query a script loops over with Lua's own for. It runs when a loop starts, so one kept is run again by the next loop.
/// </summary>
internal sealed class LuaQuery : LuaTable
{
    private readonly Func<object?, object?, List<object?[]>> _run;
    private List<object?[]>? _found;
    private object? _scope, _dimension;
    private int _next;

    public LuaQuery(Func<object?, object?, List<object?[]>> run)
    {
        _run = run;
        this["in_scope"] = new Func<LuaQuery, object, LuaQuery>((query, scope) => query.Narrowed(scope, null));
        this["in_dimension"] = new Func<LuaQuery, object, LuaQuery>((query, dimension) => query.Narrowed(null, dimension));
    }

    private LuaQuery Narrowed(object? scope, object? dimension)
        => _scope is null && _dimension is null
            ? new LuaQuery(_run) { _scope = scope, _dimension = dimension }
            : throw new InvalidOperationException("A query is narrowed once, to a scope or to a dimension");

    /// <summary>What Lua's for calls for each turn, with nil for the last value the first time.</summary>
    protected override LuaResult OnCall(object[] args)
    {
        if (args.Length < 2 || args[1] is null || _found is null)
            (_found, _next) = (_run(_scope, _dimension), 0);
        if (_next < _found.Count)
            return new LuaResult(_found[_next++]);

        _found = null;
        return new LuaResult([null]);
    }

    /// <summary>Any C# collection, for Lua's own for.</summary>
    public static Func<object?, object?, object?> Each(IEnumerable all)
    {
        var walk = all.GetEnumerator();
        return (_, _) => walk.MoveNext() ? walk.Current : null;
    }
}
