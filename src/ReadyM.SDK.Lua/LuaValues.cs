using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using Neo.IronLua;
using ReadyM.Native.Container;

namespace ReadyM.SDK.Lua;

/// <summary>
/// Between a script's values and C#'s, both ways: the one place that says what a script gets of a C# value, and what a
/// table or a string of its own becomes.
/// </summary>
internal sealed partial class LuaBindings
{
    /// <summary>
    /// Reflection boxes both structs and object results. Only a declared value result is a snapshot.
    /// </summary>
    public object? ToLua(object? value, Type declaredType)
    {
        if (declaredType.IsValueType && value is not (null or INativeString))
            return ToLua(LuaArgument.ByValue(value, declaredType).Value);

        // A private implementation can still expose a public contract. Retain the
        // contract for member lookup and the same adapter across fluent calls.
        if (declaredType.IsInterface && declaredType.IsVisible && value != null
            && !value.GetType().IsValueType && !value.GetType().IsVisible)
            return AsContract(value, declaredType);
        return ToLua(value);
    }

    private readonly ConditionalWeakTable<object, Dictionary<Type, LuaObject>> _contracts = new();

    internal object? AsContract(object? value, Type contract)
    {
        if (value == null)
            return null;
        var views = _contracts.GetOrCreateValue(value);
        return views.TryGetValue(contract, out var view)
            ? view : views[contract] = new LuaObject(this, value, contract);
    }

    /// <summary>Preserve the identity and permissions of existing references and prepared snapshots.</summary>
    public object? ToLua(object? value) => value switch
    {
        null or string or bool or Delegate or LuaTable or LuaObject or LuaResult => value,
        // ReadyLua represents integral values with a signed 64-bit integer, including service tick counts.
        ulong number when number <= long.MaxValue => (long)number,
        INativeString text => text.ToManaged(),
        Type type => TypeTable(type),
        IList list => new LuaList(new ListItems(this, list)),
        _ => value,
    };

    public static object? Unwrap(object? value)
        => Neo.IronLua.Lua.RtConvertValue(UnwrapAdapter(value), typeof(object));

    /// <summary>Remove SDK adapters without converting Lua numbers before CLR overload selection.</summary>
    internal static object? UnwrapAdapter(object? value) => value switch
    {
        LuaObject wrapped => wrapped.Value,
        LuaList { Items: ListItems { List: var list } } => list,
        LuaTypeTable type => type.Type,
        LuaDeclared { Type: { } type } => type,
        LuaResult results => UnwrapAdapter(results[0]),
        _ => value,
    };

    /// <summary>A value a script passes, as the type a parameter or a member has.</summary>
    /// <exception cref="ArgumentException">A table names a member the type does not have, or gives it the wrong value.</exception>
    /// <exception cref="InvalidOperationException">A text is too long for the type.</exception>
    public bool TryConvert(object? value, Type target, out object? converted)
    {
        converted = value = target == typeof(LuaTable) ? value : Unwrap(value);
        var type = Nullable.GetUnderlyingType(target) ?? target;
        if (value is null)
            return type != target || !target.IsValueType;
        if (type.IsInstanceOfType(value))
            return true;

        if (typeof(Delegate).IsAssignableFrom(type) && Neo.IronLua.Lua.RtInvokeable(value))
        {
            converted = Create(type, value);
            return true;
        }

        if (IsNumber(type) || type.IsEnum)
            return ConvertNumber(value, type, out converted);

        if (value is string text && type.IsAssignableTo(typeof(INativeString)))
        {
            converted = Activator.CreateInstance(type, BindingFlags.DoNotWrapExceptions, null, [text, false], null);
            return true;
        }

        // A C# value that converts by itself, as an area does to a scope
        if (ImplicitConversion(value.GetType(), type) is { } conversion)
        {
            converted = conversion.Invoke(null, BindingFlags.DoNotWrapExceptions, null, [value], null);
            return true;
        }

        // Last, since making one can refuse a member by name
        if (value is LuaTable table && value.GetType() == typeof(LuaTable) && IsMadeFromTable(type))
        {
            converted = FromTable(table, type);
            return true;
        }

        return false;
    }

    /// <summary>A collection of the table's items, or a new value with the members the table names.</summary>
    public object FromTable(LuaTable table, Type type)
    {
        if (ItemOf(type) is { } item)
            return Collection(table, type, item);
        if (!type.IsValueType && type.GetConstructor([]) is null)
            throw new ArgumentException($"{type.Name} is not made from a table: it has no constructor without parameters");

        var made = Activator.CreateInstance(type)!;
        foreach (var (name, value) in table.Members)
        {
            var member = (MemberInfo?)type.GetProperty(name) ?? type.GetField(name)
                ?? throw new ArgumentException($"{type.Name} has no {name}{LuaNames.Closest(name, type.GetMembers().Where(one => one is PropertyInfo or FieldInfo).Select(one => one.Name))}");
            Set(made, member, value);
        }

        return made;
    }

    internal object? ConvertMember(MemberInfo member, object? value)
    {
        var type = member is PropertyInfo property ? property.PropertyType : ((FieldInfo)member).FieldType;
        if (!TryConvert(value, type, out var converted))
            throw new ArgumentException($"{member.DeclaringType!.Name}.{member.Name} is a {type.Name}, got {Shown(value)}");

        return converted;
    }

    public void Set(object target, MemberInfo member, object? value)
    {
        var converted = ConvertMember(member, value);
        if (member is PropertyInfo settable)
            settable.SetValue(target, converted, BindingFlags.DoNotWrapExceptions, null, null, null);
        else
            ((FieldInfo)member).SetValue(target, converted);
    }

    /// <summary>The value and its type, for a message.</summary>
    public static string Shown(object? value) => Unwrap(value) switch
    {
        null => "nil",
        LuaTable => "a table",
        string text => $"'{text}'",
        Type type => $"the type {type.Name}",
        Delegate => "a function",
        var one => $"{one} ({one.GetType().Name})",
    };

    private static bool IsMadeFromTable(Type type)
        => ItemOf(type) is not null || !type.IsPrimitive && !type.IsEnum && !type.IsInterface && !type.IsAbstract && type != typeof(string) && type != typeof(object);

    // What a list, a set or an array holds, by the one interface all of them have
    private static Type? ItemOf(Type type)
    {
        if (type == typeof(string))
            return null;
        if (type.IsArray)
            return type.GetElementType();

        var all = type.IsInterface ? type.GetInterfaces().Append(type) : type.GetInterfaces();
        return all.FirstOrDefault(one => one.IsGenericType && one.GetGenericTypeDefinition() == typeof(IEnumerable<>))?.GetGenericArguments()[0];
    }

    private object Collection(LuaTable table, Type type, Type item)
    {
        if (table.Members.Count > 0)
            throw new ArgumentException($"A {type.Name} is made from a list, and the table names {table.Members.Keys.First()}");

        var items = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(item))!;
        foreach (var one in table.ArrayList)
            items.Add(TryConvert(one, item, out var converted)
                ? converted
                : throw new ArgumentException($"The list holds {item.Name}, got {Shown(one)}"));

        if (type.IsInstanceOfType(items))
            return items;
        if (type.IsArray)
        {
            var array = Array.CreateInstance(item, items.Count);
            items.CopyTo(array, 0);
            return array;
        }

        var made = type.IsInterface ? typeof(HashSet<>).MakeGenericType(item) : type;
        return made.IsAssignableTo(type) && made.GetConstructor([typeof(IEnumerable<>).MakeGenericType(item)]) is { } from
            ? from.Invoke([items])
            : throw new ArgumentException($"A {type.Name} is not made from a list");
    }

    internal static bool TryNumber(object? value, Type type, out object? converted)
    {
        converted = null;
        return Unwrap(value) is { } number && ConvertNumber(number, type, out converted);
    }

    private static bool ConvertNumber(object value, Type type, out object? converted)
    {
        if (IsNumber(value.GetType()))
            return Number(value, type, out converted);
        if (ImplicitConversion(value.GetType(), type) is { } conversion)
        {
            converted = conversion.Invoke(null, BindingFlags.DoNotWrapExceptions, null, [value], null);
            return true;
        }

        // C# has an explicit conversion from an enum to its numeric representation.
        converted = null;
        return value is Enum && IsNumber(type)
            && Number(Convert.ChangeType(value, Enum.GetUnderlyingType(value.GetType()), CultureInfo.InvariantCulture), type, out converted);
    }

    private static bool Number(object value, Type type, out object? converted)
    {
        converted = null;
        var whole = type.IsEnum || type != typeof(float) && type != typeof(double) && type != typeof(decimal);
        if (whole && value is float or double && Convert.ToDouble(value, CultureInfo.InvariantCulture) % 1 != 0)
            return false;

        try
        {
            var number = Convert.ChangeType(value, type.IsEnum ? Enum.GetUnderlyingType(type) : type, CultureInfo.InvariantCulture);
            converted = type.IsEnum ? Enum.ToObject(type, number) : number;
            return true;
        }
        catch (OverflowException)
        {
            return false;
        }
    }

    private static bool IsNumber(Type type)
        => !type.IsEnum && Type.GetTypeCode(type) is >= TypeCode.SByte and <= TypeCode.Decimal;

    private static MethodInfo? ImplicitConversion(Type from, Type to)
        => from.GetMethods(BindingFlags.Public | BindingFlags.Static).Concat(to.GetMethods(BindingFlags.Public | BindingFlags.Static))
            .FirstOrDefault(method => method.Name == "op_Implicit" && method.ReturnType == to && Bare(method.GetParameters()[0].ParameterType) == from);

    internal static Type Bare(Type type) => type.IsByRef ? type.GetElementType()! : type;
}
