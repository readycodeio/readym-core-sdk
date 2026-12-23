using System.Collections;
using System.Dynamic;
using System.Linq.Expressions;
using System.Reflection;

namespace ReadyM.SDK.Lua;

/// <summary>
/// A C# value in a script's hands: a service, an entity, an id, an entry of a list. Its members are found by the rules of
/// LuaMembers.
/// </summary>
/// <remarks>
/// A struct, since Lua compares two objects of a class by reference: two of one entity have to be one key of a table.
/// </remarks>
// FixMe(2026-12-23-lua-parity-fast): stands in for what ReadyLua is asked for, so that the agreed syntax runs on it as it
// is. A script gets the C# value itself once ReadyLua binds it by these rules.
internal readonly struct LuaObject(object value) : IDynamicMetaObjectProvider, IEnumerable, IEquatable<LuaObject>
{
    public object Value => value;

    public bool Equals(LuaObject other) => value.Equals(other.Value);

    public override bool Equals(object? other) => other is LuaObject one && Equals(one);

    public override int GetHashCode() => value.GetHashCode();

    public override string ToString() => value.ToString() ?? "";

    public IEnumerator GetEnumerator() => value is IEnumerable all
        ? all.Cast<object?>().Select(LuaValues.ToLua).GetEnumerator()
        : throw new InvalidOperationException($"{value.GetType().Name} is no collection, so foreach cannot go over it");

    public DynamicMetaObject GetMetaObject(Expression parameter) => new LuaObjectBinding(parameter, this);
}

/// <summary>What ReadyLua compiles a script's use of a LuaObject to: a call by name.</summary>
internal sealed class LuaObjectBinding(Expression expression, LuaObject value)
    : DynamicMetaObject(expression, BindingRestrictions.GetTypeRestriction(expression, typeof(LuaObject)), value)
{
    public override DynamicMetaObject BindGetMember(GetMemberBinder binder) => To(nameof(Get), Expression.Constant(binder.Name));

    public override DynamicMetaObject BindSetMember(SetMemberBinder binder, DynamicMetaObject value)
        => To(nameof(Set), Expression.Constant(binder.Name), Object(value));

    public override DynamicMetaObject BindInvokeMember(InvokeMemberBinder binder, DynamicMetaObject[] args)
        => To(nameof(Call), Expression.Constant(binder.Name), Expression.NewArrayInit(typeof(object), args.Select(Object)));

    public override DynamicMetaObject BindBinaryOperation(BinaryOperationBinder binder, DynamicMetaObject arg)
        => To(nameof(Operate), Expression.Constant(binder.Operation), Object(arg));

    private DynamicMetaObject To(string method, params Expression[] arguments)
        => new(Expression.Call(typeof(LuaObjectBinding).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)!, [Object(this), .. arguments]), Restrictions);

    private static Expression Object(DynamicMetaObject one) => Expression.Convert(one.Expression, typeof(object));

    private static object? Get(object self, string name) => Members(self, name, out var target).Get(target, name);

    private static object? Set(object self, string name, object? value)
    {
        Members(self, name, out var target).Set(target, name, value);
        return value;
    }

    private static object? Call(object self, string name, object?[] arguments) => Members(self, name, out var target).Call(target, name, arguments);

    private static object? Operate(object self, ExpressionType operation, object? other) => LuaOperators.Apply(operation, ((LuaObject)self).Value, other);

    private static LuaMembers Members(object self, string name, out object target)
    {
        target = ((LuaObject)self).Value;
        if (target is LuaEntityCalls entities && !LuaMembers.Of(typeof(LuaEntityCalls)).HasOwn(name))
            target = entities.Entities;
        return LuaMembers.Of(target.GetType());
    }
}

/// <summary>C#'s operators on a script's values.</summary>
internal static class LuaOperators
{
    private static readonly Dictionary<ExpressionType, string> Names = new()
    {
        [ExpressionType.Add] = "op_Addition", [ExpressionType.Subtract] = "op_Subtraction", [ExpressionType.Multiply] = "op_Multiply",
        [ExpressionType.Divide] = "op_Division", [ExpressionType.LessThan] = "op_LessThan", [ExpressionType.LessThanOrEqual] = "op_LessThanOrEqual",
        [ExpressionType.GreaterThan] = "op_GreaterThan", [ExpressionType.GreaterThanOrEqual] = "op_GreaterThanOrEqual",
    };

    public static object? Apply(ExpressionType operation, object left, object? right)
    {
        if (operation is ExpressionType.Equal or ExpressionType.NotEqual)
            return Equal(left, LuaValues.Unwrap(right)) == (operation == ExpressionType.Equal);

        var other = LuaValues.Unwrap(right);
        if (!Names.TryGetValue(operation, out var name))
            throw new InvalidOperationException($"{left.GetType().Name} has no operator for {operation}");

        var operators = new[] { left.GetType(), other?.GetType() }.OfType<Type>().Distinct()
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static)).Where(method => method.Name == name).ToList();
        return operators.Count > 0
            ? LuaValues.ToLua(LuaCall.Invoke($"{left.GetType().Name} {operation}", operators, null, [left, other])[0])
            : throw new InvalidOperationException($"{left.GetType().Name} has no operator for {operation}");
    }

    // Two of a type by their own Equals; of two types when one converts to the other, as a form id does to a network form id
    private static bool Equal(object left, object? right)
        => right is not null && (left.Equals(right)
            || left.GetType() != right.GetType() && (Converts(right, left) || Converts(left, right)));

    private static bool Converts(object value, object to)
        => value is not Neo.IronLua.LuaTable && LuaValues.ToCSharp(value, to.GetType(), out var converted) is not null && to.Equals(converted);
}
