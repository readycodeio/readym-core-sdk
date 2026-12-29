using System.Reflection;
using Neo.IronLua;

namespace ReadyM.SDK.Lua;

/// <summary>
/// Resolves SDK overloads after bracket syntax supplies the explicit generic arguments.
/// </summary>
internal static class LuaCall
{
    public static object?[] Invoke(string name, IReadOnlyList<MethodBase> overloads, object? instance, object?[] arguments,
        object? self = null, Type[]? types = null, bool readOutputs = false)
    {
        string? refusal = null;
        Match? best = null;
        foreach (var overload in overloads)
        {
            if (!readOutputs && overload.GetParameters().Any(p => p.ParameterType.IsByRef && !p.IsIn))
            {
                refusal ??= "pass a writable local with ref";
                continue;
            }

            var found = Matches(overload, types ?? [], self is null ? arguments : [self, .. arguments], ref refusal);
            if (found is not null && (best is null || found.Distance < best.Distance))
                best = found;
        }

        if (best is null)
            throw new ArgumentException($"{name} takes no ({string.Join(", ", arguments.Select(LuaValues.Shown))})" + (refusal is null ? "" : $": {refusal}"));

        var result = best.Method is ConstructorInfo constructor
            ? constructor.Invoke(BindingFlags.DoNotWrapExceptions, null, best.Arguments, null)
            : best.Method.Invoke(best.Method.IsStatic ? null : instance, BindingFlags.DoNotWrapExceptions, null, best.Arguments, null);
        var outs = best.Method.GetParameters().Where(parameter => parameter.IsOut).Select(parameter => best.Arguments[parameter.Position]);
        return best.Method is MethodInfo { ReturnType: var returned } && returned == typeof(void) ? [.. outs] : [result, .. outs];
    }

    /// <summary>Return a single collection directly so a for loop iterates its elements.</summary>
    public static object? ToLua(IReadOnlyList<object?> results)
        => results is [var only] ? LuaValues.ToLua(only) : new LuaResult([.. results.Select(LuaValues.ToLua)]);

    /// <summary>Keep CLR signatures intact so ReadyLua can bind writable arguments.</summary>
    public static ILuaMethod Resolve(string name, object? target, IReadOnlyList<MethodInfo> overloads, Type[] types)
    {
        var methods = overloads.Where(method => method.GetGenericArguments().Length == types.Length)
            .Select(method => types.Length == 0 ? method : method.MakeGenericMethod(types)).ToArray();
        return methods.Length switch
        {
            0 => throw new ArgumentException($"{name} has no overload taking {types.Length} type arguments"),
            1 => new LuaMethod(target, methods[0]),
            _ => new LuaOverloadedMethod(target, methods),
        };
    }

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
                    refusal ??= $"supply type arguments in [{string.Join(", ", all.Select(one => one.Name))}]";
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
