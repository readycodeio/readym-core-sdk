using System.Collections;
using System.Dynamic;
using System.Reflection;
using Neo.IronLua;
using ReadyM.SDK.Entities;

namespace ReadyM.SDK.Lua;

/// <summary>Adapter for SDK service hooks and generated shape members. Ordinary values go straight to NeoLua.</summary>
internal sealed class LuaObject(object value, LuaMod? owner = null, Type? contract = null) : DynamicObject, IEnumerable
{
    internal LuaObject WithOwner(LuaMod mod) => new(value, mod, contract);

    internal object Value => System.Runtime.CompilerServices.RuntimeHelpers.GetObjectValue(value);

    public override string ToString() => value.ToString() ?? "";

    public IEnumerator GetEnumerator() => (value is IEntityWalkProvider query ? query.Walk() : value as IEnumerable) is { } all
        ? all.Cast<object?>().Select(LuaValues.ToLua).GetEnumerator()
        : throw new InvalidOperationException($"{value.GetType().Name} is no collection, so for cannot go over it");

    public override bool TryGetMember(GetMemberBinder binder, out object? result)
    {
        var target = Value;
        result = owner?.SpecialMember(target, binder.Name) ?? LuaMembers.Of(contract ?? target.GetType()).Get(target, binder.Name);
        return true;
    }

    public override bool TrySetMember(SetMemberBinder binder, object? assigned)
    {
        var target = Value;
        LuaMembers.Of(contract ?? target.GetType()).Set(target, binder.Name, assigned);
        return true;
    }

    public override bool TryInvokeMember(InvokeMemberBinder binder, object?[]? args, out object? result)
    {
        var target = Value;
        var members = LuaMembers.Of(contract ?? target.GetType());
        result = owner is not null && args is [var function] && members.Event(binder.Name) is { } raised
            ? owner.Subscribe(new LuaEventOf(target, raised), function!)
            : members.Call(target, binder.Name, args ?? [], owner: owner is { IsClient: true } ? owner : null);
        return true;
    }
}

/// <summary>SDK type aliases and the legacy entity query selector accept Lua type tables in brackets.</summary>
internal sealed class LuaBoundMethod(object target, string name, Type[] types, IReadOnlyList<MethodInfo>? statics = null) : DynamicObject
{
    public override bool TryGetIndex(GetIndexBinder binder, object[] indexes, out object result)
    {
        if (types.Length != 0)
            throw new ArgumentException($"{name} already has type arguments");
        result = new LuaBoundMethod(target, name, indexes.Select(index => LuaReading.TypeOf(index, name)).ToArray(), statics);
        return true;
    }

    public override bool TryInvoke(InvokeBinder binder, object?[]? args, out object? result)
    {
        var arguments = args ?? [];
        if (statics is not null)
            result = LuaCall.ToLua(LuaCall.Invoke($"{((Type)target).Name}.{name}", statics, null, arguments, types: types));
        else if (target is ILuaEntities)
            result = LuaMembers.Of(target.GetType()).Call(target, name, arguments, types);
        else if (target is Type declaring && arguments is [LuaObject self, ..] && declaring.IsInstanceOfType(self.Value))
            result = LuaMembers.Of(declaring).Call(self.Value, name, arguments[1..], types);
        else
            throw new ArgumentException($"{name} requires an explicit receiver");
        return true;
    }
}
