using System.Collections;
using System.Dynamic;
using System.Linq.Expressions;
using System.Reflection;
using Neo.IronLua;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Entities;

namespace ReadyM.SDK.Lua;

/// <summary>
/// A C# value in a script's hands: a service, an entity, an id, an entry of a list. Its members are found by the rules of
/// LuaMembers.
/// </summary>
/// <remarks>
/// The proxy exposes immutable value keys to Lua while keeping CLR callback arguments as references.
/// </remarks>
internal sealed class LuaObject(object value, LuaMod? owner = null) : IDynamicMetaObjectProvider, ILuaMethodProvider, ILuaValueProxy, ILuaEnumerable, IEquatable<LuaObject>
{
    internal LuaMod? Owner => owner;

    // The shape binder only unboxes this to a typed copy.
    internal object Receiver => value;

    // Reflection can mutate a boxed receiver. Give every call its own copy of a value.
    public object Value => System.Runtime.CompilerServices.RuntimeHelpers.GetObjectValue(value);

    public bool Equals(LuaObject? other) => other is not null && value.Equals(other.Value);

    public override bool Equals(object? other) => other is LuaObject one && Equals(one);

    public override int GetHashCode() => value.GetHashCode();

    public override string ToString() => value.ToString() ?? "";

    public IEnumerator GetEnumerator() => (value is IEntityWalkProvider query ? query.Walk() : value as IEnumerable) is { } all
        ? all.Cast<object?>().Select(LuaValues.ToLua).GetEnumerator()
        : throw new InvalidOperationException($"{value.GetType().Name} is no collection, so for cannot go over it");

    ILuaMethod ILuaMethodProvider.ResolveMethod(string name)
    {
        if (name is null)
            throw new InvalidOperationException($"{value.GetType().Name} is not callable");
        var target = Value;
        return LuaMembers.Of(target.GetType()).ResolveMethod(target, name, []);
    }

    object? ILuaMethodProvider.Unwrap(object? argument) => LuaValues.Unwrap(argument);
    object? ILuaMethodProvider.Wrap(object? result) => LuaValues.ToLua(result);

    public DynamicMetaObject GetMetaObject(Expression parameter) => new LuaObjectBinding(parameter, this);
}

/// <summary>Bind shape properties at the call site and resolve other SDK members by name.</summary>
internal sealed class LuaObjectBinding(Expression expression, LuaObject value)
    : DynamicMetaObject(expression, BindingRestrictions.GetTypeRestriction(expression, typeof(LuaObject)), value)
{
    public override DynamicMetaObject BindGetMember(GetMemberBinder binder)
        => ShapeProperty(binder.Name, null) ?? To(nameof(Get), Expression.Constant(binder.Name));

    public override DynamicMetaObject BindSetMember(SetMemberBinder binder, DynamicMetaObject value)
        => ShapeProperty(binder.Name, value) ?? To(nameof(Set), Expression.Constant(binder.Name), Object(value));

    private DynamicMetaObject? ShapeProperty(string name, DynamicMetaObject? assigned)
    {
        if (((LuaObject)Value!).Receiver is not IArchetypeQueryable shape)
            return null;
        var type = shape.GetType();
        if (!type.IsValueType || type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance) is not { } property
            || property.GetIndexParameters().Length != 0 || property.PropertyType.IsByRefLike || property.PropertyType.IsByRef
            || property.PropertyType.IsPointer || property.PropertyType.IsFunctionPointer)
            return null;

        // A single call site may receive several different shapes, all wrapped as LuaObject.
        var raw = Expression.Property(Expression.Convert(Expression, typeof(LuaObject)), nameof(LuaObject.Receiver));
        var restrictions = Restrictions.Merge(BindingRestrictions.GetExpressionRestriction(Expression.TypeEqual(raw, type)));
        var receiver = Expression.Convert(raw, type);
        if (assigned is null)
        {
            if (property.GetMethod is not { IsPublic: true } getter)
                return null;
            var read = Expression.Convert(Expression.Call(receiver, getter), typeof(object));
            return new DynamicMetaObject(Expression.Call(typeof(LuaValues), nameof(LuaValues.ToLua), null, read), restrictions);
        }

        if (!LuaMembers.CanWriteShapeProperty(property))
            return null;
        var converted = Expression.Call(typeof(LuaValues), nameof(LuaValues.ConvertMember), null, Expression.Constant(property), Object(assigned));
        var write = Expression.Call(receiver, property.SetMethod!, Expression.Convert(converted, property.PropertyType));
        return new DynamicMetaObject(Expression.Block(write, Object(assigned)), restrictions);
    }

    public override DynamicMetaObject BindInvokeMember(InvokeMemberBinder binder, DynamicMetaObject[] args)
        => To(nameof(Call), Expression.Constant(binder.Name), Expression.NewArrayInit(typeof(object), args.Select(Object)));

    public override DynamicMetaObject BindBinaryOperation(BinaryOperationBinder binder, DynamicMetaObject arg)
    {
        if (binder.Operation is ExpressionType.Equal or ExpressionType.NotEqual)
            return To(nameof(Equal), Object(arg), Expression.Constant(binder.Operation == ExpressionType.Equal));

        // Reuse the script's binder, including its integer division mode. Only the SDK
        // representation of the operands and the result belongs to this adapter.
        Expression Raw(DynamicMetaObject operand) => Expression.Call(typeof(LuaValues), nameof(LuaValues.Unwrap), null, Object(operand));
        var result = Expression.Dynamic(binder, typeof(object), Raw(this), Raw(arg));
        return new DynamicMetaObject(Expression.Call(typeof(LuaValues), nameof(LuaValues.ToLua), null, result), Restrictions);
    }

    private DynamicMetaObject To(string method, params Expression[] arguments)
        => new(Expression.Call(typeof(LuaObjectBinding).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)!, [Object(this), .. arguments]), Restrictions);

    private static Expression Object(DynamicMetaObject one) => Expression.Convert(one.Expression, typeof(object));

    private static object? Get(object self, string name)
    {
        var wrapper = (LuaObject)self;
        var target = wrapper.Value;
        return wrapper.Owner?.SpecialMember(target, name) ?? LuaMembers.Of(target.GetType()).Get(target, name);
    }

    private static object? Set(object self, string name, object? value)
    {
        var target = ((LuaObject)self).Value;
        LuaMembers.Of(target.GetType()).Set(target, name, value);
        return value;
    }

    private static object? Call(object self, string name, object?[] arguments)
    {
        var target = ((LuaObject)self).Value;
        var members = LuaMembers.Of(target.GetType());
        if (((LuaObject)self).Owner is { } mod && arguments is [var function] && members.Event(name) is { } raised)
            return mod.Subscribe(new LuaEventOf(target, raised), function!);
        var owner = ((LuaObject)self).Owner;
        return members.Call(target, name, arguments, owner: owner is { IsClient: true } ? owner : null);
    }

    // SDK handles can also compare equal across an implicit conversion (for example FormId).
    private static object Equal(object self, object? other, bool equal)
    {
        var left = ((LuaObject)self).Value;
        var right = LuaValues.Unwrap(other);
        return equal == (right is not null && (left.Equals(right)
            || left.GetType() != right.GetType() && (Converts(right, left) || Converts(left, right))));
    }

    private static bool Converts(object value, object to)
        => value is not Neo.IronLua.LuaTable && LuaValues.TryConvert(value, to.GetType(), out var converted) && to.Equals(converted);
}

/// <summary>Retain the receiver when a script selects a generic method or stores it for later.</summary>
internal sealed class LuaBoundMethod(object target, string name, Type[] types, IReadOnlyList<MethodInfo>? statics = null) : DynamicObject, ILuaMethodProvider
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
        // A stored member can also be called as f(receiver, ...).
        if (statics is null && types.Length == 0 && arguments is [LuaObject self, ..] && self.Value.Equals(target))
            arguments = arguments[1..];
        result = statics is null
            ? LuaMembers.Of(target.GetType()).Call(target, name, arguments, types)
            : LuaCall.ToLua(LuaCall.Invoke($"{((Type)target).Name}.{name}", statics, null, arguments, types: types));
        return true;
    }

    ILuaMethod ILuaMethodProvider.ResolveMethod(string? member)
        => member is not null ? throw new MissingMemberException($"{name} has no {member}")
            : statics is null ? LuaMembers.Of(target.GetType()).ResolveMethod(target, name, types)
            : LuaCall.Resolve(name, null, statics, types);

    object? ILuaMethodProvider.Unwrap(object? argument) => LuaValues.Unwrap(argument);
    object? ILuaMethodProvider.Wrap(object? result) => LuaValues.ToLua(result);
}
