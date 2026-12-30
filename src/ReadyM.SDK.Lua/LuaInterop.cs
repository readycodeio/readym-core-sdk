using System.Linq.Expressions;
using System.Reflection;
using Neo.IronLua;

namespace ReadyM.SDK.Lua;

/// <summary>A script's function as a delegate of any type. It gets as many of the arguments as it names.</summary>
internal static class LuaDelegates
{
    public static Delegate Create(Type type, object function, LuaMod? owner = null)
    {
        var signature = type.GetMethod("Invoke")!;
        var parameters = signature.GetParameters().Select(parameter => Expression.Parameter(parameter.ParameterType, parameter.Name)).ToList();
        if (parameters.FirstOrDefault(parameter => parameter.IsByRef || parameter.Type.IsByRefLike) is { } refused)
            throw new ArgumentException($"A Lua function cannot be a {type.Name}: its {refused.Name} is a reference");

        var values = Expression.NewArrayInit(typeof(object), parameters.Select(parameter => Expression.Convert(parameter, typeof(object))));
        if (owner != null && signature.ReturnType == typeof(void))
        {
            Action<object?[]> callback = args => owner.InvokeHandler(function, args);
            return Expression.Lambda(type, Expression.Invoke(Expression.Constant(callback), values), parameters).Compile();
        }

        var result = Expression.Call(
            typeof(LuaDelegates).GetMethod(nameof(Call), BindingFlags.NonPublic | BindingFlags.Static)!,
            Expression.Constant(function), Expression.Constant(signature.ReturnType),
            values);
        return Expression.Lambda(type, signature.ReturnType == typeof(void) ? result : Expression.Convert(result, signature.ReturnType), parameters).Compile();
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
        => ((LuaResult)Neo.IronLua.Lua.RtInvoke(function, [.. arguments.Select(LuaValues.ToLua)]))[0];
}
