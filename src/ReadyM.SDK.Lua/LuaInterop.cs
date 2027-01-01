using System.Linq.Expressions;
using System.Reflection;
using Neo.IronLua;

namespace ReadyM.SDK.Lua;

/// <summary>A script's function as a delegate of any type. It gets as many of the arguments as it names.</summary>
internal static class LuaDelegates
{
    public static Delegate Create(Type type, object function, LuaMod? owner = null)
    {
        if (owner != null && type.GetMethod("Invoke")!.ReturnType == typeof(void))
            return CreateHandler(type, args => owner.InvokeHandler(function, args));

        var (signature, parameters, values) = Signature(type);
        var result = Expression.Call(
            typeof(LuaDelegates).GetMethod(nameof(Call), BindingFlags.NonPublic | BindingFlags.Static)!,
            Expression.Constant(function), Expression.Constant(signature.ReturnType),
            values);
        return Expression.Lambda(type, signature.ReturnType == typeof(void) ? result : Expression.Convert(result, signature.ReturnType), parameters).Compile();
    }

    // Enter Lua directly. Going through a CLR object[] delegate would try to export immutable snapshots.
    public static Delegate CreateHandler(Type type, Action<object?[]> callback)
    {
        var (_, parameters, values) = Signature(type);
        return Expression.Lambda(type, Expression.Invoke(Expression.Constant(callback), values), parameters).Compile();
    }

    // A callback through the SDK adapter can supply a context containing entity
    // shapes. Reading these members must still see the mod's mixins and lists.
    // Discover the shape once when compiling the delegate, never in the callback.
    private static Expression Argument(ParameterExpression parameter)
    {
        var type = parameter.Type;
        var context = type.IsClass && type.GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Any(property => typeof(Archetypes.IArchetypeQueryable).IsAssignableFrom(property.PropertyType));
        return Expression.Call(typeof(LuaValues), context ? nameof(LuaValues.AsContract) : nameof(LuaValues.ToLua), null,
            Expression.Convert(parameter, typeof(object)), Expression.Constant(type, typeof(Type)));
    }

    private static (MethodInfo Method, List<ParameterExpression> Parameters, NewArrayExpression Values) Signature(Type type)
    {
        var signature = type.GetMethod("Invoke")!;
        var parameters = signature.GetParameters().Select(parameter => Expression.Parameter(parameter.ParameterType, parameter.Name)).ToList();
        if (parameters.FirstOrDefault(parameter => parameter.IsByRef || parameter.Type.IsByRefLike) is { } refused)
            throw new ArgumentException($"A Lua function cannot be a {type.Name}: its {refused.Name} is a reference");

        var values = Expression.NewArrayInit(typeof(object), parameters.Select(Argument));
        return (signature, parameters, values);
    }

    private static object? Call(object function, Type returns, object?[] arguments)
    {
        var result = Invoke(function, arguments);
        if (returns == typeof(void))
            return null;

        return LuaValues.TryConvert(result, returns, out var converted)
            ? converted
            : throw new InvalidCastException($"The function has to return a {returns.Name}, and returned {LuaValues.Shown(result)}");
    }

    /// <summary>The function's first result. It gets the arguments as a script takes them.</summary>
    public static object? Invoke(object function, params object?[] arguments)
        => ((LuaResult)Neo.IronLua.Lua.RtInvoke(function, [.. arguments.Select(arg => LuaArgument.ByReference(LuaValues.ToLua(arg)))]))[0];
}
