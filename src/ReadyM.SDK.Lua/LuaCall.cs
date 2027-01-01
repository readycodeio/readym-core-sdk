using System.Reflection;
using Neo.IronLua;

namespace ReadyM.SDK.Lua;

/// <summary>
/// Resolves SDK overloads after bracket syntax supplies the explicit generic arguments.
/// </summary>
internal static class LuaCall
{
    public static object?[] Invoke(string name, IReadOnlyList<MethodBase> overloads, object? instance, object?[] arguments,
        object? self = null, Type[]? types = null, LuaMod? owner = null)
    {
        string? refusal = null;
        // Only a call in the final argument position supplies all of its results.
        if (arguments is [.., LuaResult tail])
            arguments = [.. arguments[..^1], .. tail.Values];
        if (self is not null)
            arguments = [self, .. arguments];
        var candidates = new List<MethodBase>();
        foreach (var overload in overloads)
        {
            if (overload.GetParameters().Reverse().SkipWhile(p => p.IsOut).Any(p => p.ParameterType.IsByRef && !p.IsIn))
            {
                refusal ??= "pass a writable local with ref";
                continue;
            }

            if (types is not { Length: > 0 })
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

        // Delegate ranking and generic inference to NeoLua. Preserve Lua integers until binding.
        var signatures = candidates.OfType<MethodInfo>().ToArray();
        // A client subscription needs an owner-bound callback and disposal on unload.
        // Prepare its delegate through the same path as a single registration overload.
        var registrations = owner != null && signatures.All(method => method.ReturnType == typeof(IDisposable)
            && method.GetParameters().Any(p => typeof(Delegate).IsAssignableFrom(p.ParameterType)));
        if (!registrations && signatures.Length > 0 && (signatures.Length > 1 || signatures[0].ContainsGenericParameters))
        {
            var methods = new LuaOverloadedMethod(instance, signatures);
            var result = (LuaResult)Neo.IronLua.Lua.RtInvoke(methods, [.. arguments.Select(arg =>
                LuaArgument.ByReference(LuaValues.UnwrapAdapter(arg)))]);
            // The binder returns the values without the selected signature.
            // Recover a contract only when every result-bearing overload agrees.
            if (result.Values is [object item] && !item.GetType().IsValueType && !item.GetType().IsVisible
                && signatures.Select(m => m.ReturnType).Where(t => t != typeof(void)).Distinct().ToArray() is [var contract]
                && contract.IsInterface && contract.IsInstanceOfType(item))
                return [LuaValues.ToLua(item, contract)];
            return [.. result.Values.Select(LuaValues.ToLua)];
        }

        foreach (var method in candidates)
        {
            if (method is MethodInfo { ReturnType: { IsByRefLike: true } stack })
                refusal = $"it returns a {stack.Name}, which a script cannot hold";
            else if (Prepare(method, arguments, owner) is { } passed)
            {
                var results = Invoke(method, instance, passed);
                // Client registrations such as key binds return a removable subscription.
                if (owner != null && method is MethodInfo info && info.ReturnType == typeof(IDisposable)
                    && passed.Any(p => p is Delegate) && results is [var returned]
                    && LuaValues.UnwrapAdapter(returned) is IDisposable subscription)
                    owner.Track(subscription.Dispose);
                return results;
            }
        }

        throw new ArgumentException($"{name} takes no ({string.Join(", ", arguments.Select(LuaValues.Shown))})" + (refusal is null ? "" : $": {refusal}"));
    }

    private static object?[] Invoke(MethodBase method, object? instance, object?[] passed)
    {
        var result = method is ConstructorInfo constructor
            ? constructor.Invoke(BindingFlags.DoNotWrapExceptions, null, passed, null)
            : method.Invoke(method.IsStatic ? null : instance, BindingFlags.DoNotWrapExceptions, null, passed, null);
        var outs = method.GetParameters().Where(parameter => parameter.IsOut)
            .Select(parameter => LuaValues.ToLua(passed[parameter.Position], parameter.ParameterType.GetElementType()!));
        var returned = method is MethodInfo info ? info.ReturnType : method.DeclaringType!;
        return returned == typeof(void) ? [.. outs] : [LuaValues.ToLua(result, returned), .. outs];
    }

    /// <summary>Return a single collection directly so a for loop iterates its elements.</summary>
    public static object? ToLua(IReadOnlyList<object?> results)
        => results is [var only] ? only : new LuaResult([.. results]);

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
