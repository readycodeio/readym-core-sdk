using System.Reflection;
using Neo.IronLua;

namespace ReadyM.SDK.Lua;

/// <summary>
/// Resolves SDK overloads after bracket syntax supplies the explicit generic arguments.
/// </summary>
internal static class LuaCall
{
    public static object?[] Invoke(string name, IReadOnlyList<MethodBase> overloads, object? instance, object?[] arguments,
        object? self = null, Type[]? types = null, bool readOutputs = false, LuaMod? owner = null)
    {
        string? refusal = null;
        if (self is not null)
            arguments = [self, .. arguments];
        var candidates = new List<MethodBase>();
        foreach (var overload in overloads)
        {
            if (!readOutputs && overload.GetParameters().Any(p => p.ParameterType.IsByRef && !p.IsIn))
            {
                refusal ??= "pass a writable local with ref";
                continue;
            }

            if (types is not { Length: > 0 } || overload.IsGenericMethodDefinition && overload.GetGenericArguments().Length > types.Length)
                candidates.Add(overload);
            else if (overload is MethodInfo { IsGenericMethodDefinition: true } method && method.GetGenericArguments().Length == types.Length)
            {
                try
                {
                    candidates.Add(method.MakeGenericMethod(types));
                }
                catch (ArgumentException ex)
                {
                    refusal = ex.InnerException?.Message ?? ex.Message;
                }
            }
        }

        // ReadyLua chooses the closed CLR signature. SDK conversions are stricter than
        // Lua coercions and can also accept a table, native string or entity handle.
        object?[]? raw = null;
        while (candidates.Count > 0)
        {
            var method = candidates is [var only] && !only.ContainsGenericParameters
                ? only : Neo.IronLua.Lua.RtResolveOverload(candidates, raw ??= arguments.Select(LuaValues.Unwrap).ToArray(), types);
            if (method is null)
            {
                if (candidates.FirstOrDefault(m => m.IsGenericMethodDefinition) is { } generic)
                    refusal ??= $"supply type arguments in [{string.Join(", ", generic.GetGenericArguments().Select(t => t.Name))}]";
                break;
            }
            if (method is MethodInfo { ReturnType: { IsByRefLike: true } stack })
                refusal = $"it returns a {stack.Name}, which a script cannot hold";
            else if (Prepare(method, arguments, owner) is { } passed)
            {
                var results = Invoke(method, instance, passed);
                // Client registrations such as key binds return a removable subscription.
                if (owner != null && method is MethodInfo info && info.ReturnType == typeof(IDisposable)
                    && passed.Any(p => p is Delegate) && results is [IDisposable subscription])
                    owner.Track(subscription.Dispose);
                return results;
            }

            if (!candidates.Remove(method) && method is MethodInfo { IsGenericMethod: true } closed)
                candidates.Remove(closed.GetGenericMethodDefinition());
        }

        throw new ArgumentException($"{name} takes no ({string.Join(", ", arguments.Select(LuaValues.Shown))})" + (refusal is null ? "" : $": {refusal}"));
    }

    private static object?[] Invoke(MethodBase method, object? instance, object?[] passed)
    {
        var result = method is ConstructorInfo constructor
            ? constructor.Invoke(BindingFlags.DoNotWrapExceptions, null, passed, null)
            : method.Invoke(method.IsStatic ? null : instance, BindingFlags.DoNotWrapExceptions, null, passed, null);
        var outs = method.GetParameters().Where(parameter => parameter.IsOut).Select(parameter => passed[parameter.Position]);
        return method is MethodInfo { ReturnType: var returned } && returned == typeof(void) ? [.. outs] : [result, .. outs];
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

    private static object?[]? Prepare(MethodBase overload, object?[] arguments, LuaMod? owner)
    {
        var parameters = overload.GetParameters();
        var given = parameters.Where(parameter => !parameter.IsOut).ToList();
        if (given is [.., var last] && last.IsDefined(typeof(ParamArrayAttribute)) && arguments.Length >= given.Count - 1
            && !(arguments.Length == given.Count && LuaValues.Unwrap(arguments[^1])?.GetType() == last.ParameterType))
            arguments = [.. arguments[..(given.Count - 1)], Rest(arguments[(given.Count - 1)..], last.ParameterType.GetElementType()!)];
        if (arguments.Length > given.Count || given.Skip(arguments.Length).Any(parameter => !parameter.HasDefaultValue))
            return null;

        var passed = new object?[parameters.Length];
        var next = 0;
        foreach (var parameter in given)
        {
            if (next >= arguments.Length)
            {
                passed[parameter.Position] = parameter.DefaultValue;
                continue;
            }

            if (!LuaValues.TryConvert(arguments[next++], LuaValues.Bare(parameter.ParameterType), out passed[parameter.Position], owner))
                return null;
        }

        return passed;
    }

    // What a params parameter collects; null in an array of values makes the overload not fit
    private static object? Rest(object?[] arguments, Type item)
    {
        var rest = Array.CreateInstance(item, arguments.Length);
        for (var i = 0; i < arguments.Length; i++)
        {
            if (!LuaValues.TryConvert(arguments[i], item, out var converted))
                return typeof(void);
            rest.SetValue(converted, i);
        }

        return rest;
    }
}
