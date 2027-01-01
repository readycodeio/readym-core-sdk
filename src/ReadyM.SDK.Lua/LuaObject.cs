using System.Collections;
using System.Dynamic;
using System.Reflection;
using Neo.IronLua;

namespace ReadyM.SDK.Lua;

/// <summary>Exposes a public contract or generated shape members for a callback payload. Service lookups return the original CLR instance.</summary>
internal sealed class LuaObject(LuaBindings bindings, object value, Type? contract = null) : DynamicObject, IEnumerable
{
    internal object Value => System.Runtime.CompilerServices.RuntimeHelpers.GetObjectValue(value);

    public override string ToString() => value.ToString() ?? "";

    public IEnumerator GetEnumerator() => value is IEnumerable all
        ? all.Cast<object?>().Select(bindings.ToLua).GetEnumerator()
        : throw new InvalidOperationException($"{value.GetType().Name} is no collection, so for cannot go over it");

    public override bool TryGetMember(GetMemberBinder binder, out object? result)
    {
        var target = Value;
        result = bindings.Members(contract ?? target.GetType()).Get(target, binder.Name);
        return true;
    }

    public override bool TrySetMember(SetMemberBinder binder, object? assigned)
    {
        var target = Value;
        bindings.Members(contract ?? target.GetType()).Set(target, binder.Name, assigned);
        return true;
    }

    public override bool TryInvokeMember(InvokeMemberBinder binder, object?[]? args, out object? result)
    {
        var target = Value;
        var members = bindings.Members(contract ?? target.GetType());
        result = members.Call(target, binder.Name, args ?? []);
        return true;
    }
}

/// <summary>SDK type aliases accept Lua type tables in brackets.</summary>
internal sealed class LuaBoundMethod(LuaBindings bindings, object target, string name, Type[] types, IReadOnlyList<MethodInfo>? statics = null) : DynamicObject
{
    public override bool TryGetIndex(GetIndexBinder binder, object[] indexes, out object result)
    {
        if (types.Length != 0)
            throw new ArgumentException($"{name} already has type arguments");
        result = new LuaBoundMethod(bindings, target, name, indexes.Select(index => LuaReading.TypeOf(index, name)).ToArray(), statics);
        return true;
    }

    public override bool TryInvoke(InvokeBinder binder, object?[]? args, out object? result)
    {
        var arguments = args ?? [];
        if (statics is not null)
            result = LuaBindings.Results(bindings.CallClr($"{((Type)target).Name}.{name}", statics, null, arguments, types: types));
        else if (target is Type declaring && arguments is [LuaObject self, ..] && declaring.IsInstanceOfType(self.Value))
            result = bindings.Members(declaring).Call(self.Value, name, arguments[1..], types);
        else
            throw new ArgumentException($"{name} requires an explicit receiver");
        return true;
    }
}
