using System.Reflection;
using Neo.IronLua;

namespace ReadyM.SDK.Lua;

/// <summary>
/// A script's call of a C# method, chosen among its overloads as C# would. The types at the start of the arguments are its
/// type arguments, unless an overload takes them as they are; one left out is taken from an argument of that type.
/// </summary>
internal static class LuaCall
{
    /// <param name="self">The object an extension method is called on.</param>
    /// <returns>The method's result, unless it has none, then its out parameters, all as C# gave them.</returns>
    /// <exception cref="ArgumentException">No overload takes the arguments.</exception>
    public static object?[] Invoke(string name, IReadOnlyList<MethodBase> overloads, object? instance, object?[] arguments, object? self = null)
        => TryInvoke(overloads, instance, arguments, self, out var results, out var refusal)
            ? results
            : throw new ArgumentException($"{name} takes no ({string.Join(", ", arguments.Select(LuaValues.Shown))})" + (refusal is null ? "" : $": {refusal}"));

    /// <returns>False when no overload takes the arguments, with why if one nearly did. What the method throws is thrown.</returns>
    public static bool TryInvoke(IReadOnlyList<MethodBase> overloads, object? instance, object?[] arguments, object? self, out object?[] results, out string? refusal)
    {
        (results, refusal) = ([], null);
        var leading = arguments.TakeWhile(one => LuaValues.Unwrap(one) is Type).Select(one => (Type)LuaValues.Unwrap(one)!).ToArray();
        Match? best = null;
        foreach (var overload in overloads)
        {
            // Taken as they are first: a method that wants a type gets it
            foreach (var count in leading.Length == 0 ? [0] : new[] { 0, leading.Length })
            {
                var found = Matches(overload, leading[..count], self is null ? arguments[count..] : [self, .. arguments[count..]], ref refusal);
                if (found is not null && (best is null || found.Distance < best.Distance))
                    best = found;
            }
        }

        if (best is null)
            return false;

        var result = best.Method is ConstructorInfo constructor
            ? constructor.Invoke(BindingFlags.DoNotWrapExceptions, null, best.Arguments, null)
            : best.Method.Invoke(best.Method.IsStatic ? null : instance, BindingFlags.DoNotWrapExceptions, null, best.Arguments, null);
        var outs = best.Method.GetParameters().Where(parameter => parameter.IsOut).Select(parameter => best.Arguments[parameter.Position]);
        results = best.Method is MethodInfo { ReturnType: var returned } && returned == typeof(void) ? [.. outs] : [result, .. outs];
        return true;
    }

    /// <summary>
    /// What a script gets of the results: the one there is as itself, since foreach would otherwise go over the results and not
    /// over the list that is the first of them.
    /// </summary>
    public static object? ToLua(IReadOnlyList<object?> results)
        => results is [var only] ? LuaValues.ToLua(only) : new LuaResult([.. results.Select(LuaValues.ToLua)]);

    private static Match? Matches(MethodBase overload, Type[] types, object?[] arguments, ref string? refusal)
    {
        var parameters = overload.GetParameters();
        var given = parameters.Where(parameter => !parameter.IsOut).ToList();
        if (given is [.., var last] && last.IsDefined(typeof(ParamArrayAttribute)) && arguments.Length >= given.Count - 1
            && !(arguments.Length == given.Count && LuaValues.Unwrap(arguments[^1])?.GetType() == last.ParameterType))
            arguments = [.. arguments[..(given.Count - 1)], Rest(arguments[(given.Count - 1)..], last.ParameterType.GetElementType()!)];
        if (arguments.Length > given.Count || given.Skip(arguments.Length).Any(parameter => !parameter.HasDefaultValue))
            return null;

        if (!overload.IsGenericMethodDefinition)
        {
            if (types.Length > 0)
                return null;
        }
        else
        {
            var all = overload.GetGenericArguments();
            if (types.Length > all.Length)
                return null;
            for (var i = types.Length; i < all.Length; i++)
            {
                var of = given.FindIndex(parameter => LuaValues.Bare(parameter.ParameterType) == all[i]);
                if (of < 0 || of >= arguments.Length || LuaValues.Unwrap(arguments[of]) is not { } value)
                {
                    refusal ??= $"it needs {all.Length} type{(all.Length == 1 ? "" : "s")} first, as in ({string.Join(", ", all.Select(one => one.Name))})";
                    return null;
                }

                all[i] = value.GetType();
            }

            types.CopyTo(all, 0);
            try
            {
                overload = ((MethodInfo)overload).MakeGenericMethod(all);
            }
            catch (ArgumentException ex)
            {
                // The type breaks one of the method's constraints, which the runtime's message names
                refusal = ex.InnerException?.Message ?? ex.Message;
                return null;
            }

            parameters = overload.GetParameters();
        }

        if (overload is MethodInfo { ReturnType: { IsByRefLike: true } stack })
        {
            refusal = $"it returns a {stack.Name}, which a script cannot hold";
            return null;
        }

        var passed = new object?[parameters.Length];
        var (distance, next) = (0, 0);
        foreach (var parameter in parameters.Where(parameter => !parameter.IsOut))
        {
            if (next >= arguments.Length)
            {
                passed[parameter.Position] = parameter.DefaultValue;
                continue;
            }

            if (LuaValues.ToCSharp(arguments[next++], LuaValues.Bare(parameter.ParameterType), out passed[parameter.Position]) is not { } one)
                return null;
            distance += one;
        }

        return new Match(distance, overload, passed);
    }

    // What a params parameter collects; null in an array of values makes the overload not fit
    private static object? Rest(object?[] arguments, Type item)
    {
        var rest = Array.CreateInstance(item, arguments.Length);
        for (var i = 0; i < arguments.Length; i++)
        {
            if (LuaValues.ToCSharp(arguments[i], item, out var converted) is null)
                return typeof(void);
            rest.SetValue(converted, i);
        }

        return rest;
    }

    private sealed record Match(int Distance, MethodBase Method, object?[] Arguments);
}
