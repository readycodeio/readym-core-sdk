using System.Collections.Concurrent;
using System.Reflection;
using Neo.IronLua;

namespace ReadyM.SDK.Lua;

/// <summary>
/// A C# type as a script holds it: called, it makes a value; its members are an enum's values, constants, static methods
/// and nested types. There is one for each type, so two are equal when their types are.
/// </summary>
internal sealed class LuaTypeTable : LuaTable, IReflectableType
{
    private static readonly ConcurrentDictionary<Type, LuaTypeTable> All = new();

    private readonly Type? _catalog;

    internal LuaTypeTable(Type type, Type? catalog = null) => (Type, _catalog) = (type, catalog);

    public Type Type { get; }

    TypeInfo IReflectableType.GetTypeInfo() => Type.GetTypeInfo();

    public static LuaTypeTable Of(Type type) => All.GetOrAdd(type, one => new LuaTypeTable(one));

    public override string ToString() => Type.Name;

    /// <summary>Entry{ Id = 7 } sets the members it names, Vector3(0, 0, 50) calls the constructor that fits.</summary>
    protected override LuaResult OnCall(object[] args)
    {
        if (Type.IsEnum || Type.IsAbstract)
            throw new InvalidOperationException($"{Type.Name} is {(Type.IsEnum ? "an enum: take one of its values" : Type.IsInterface ? "a service: use services[Type]" : "abstract")}, so it cannot be called");

        if (args is [LuaTable members] && members.GetType() == typeof(LuaTable))
            return new LuaResult(LuaValues.ToLua(LuaValues.FromTable(members, Type), Type));
        if (args is null or [] && Type.IsValueType)
            return new LuaResult(LuaValues.ToLua(Activator.CreateInstance(Type), Type));

        return new LuaResult(LuaCall.Invoke(Type.Name, Type.GetConstructors(), null, args ?? [])[0]);
    }

    protected override object? OnIndex(object key)
    {
        if (key is not string name)
            throw Missing(key);
        if (_catalog != null)
            return Of(_catalog)[name];
        if (Type.IsEnum)
            return Enum.TryParse(Type, name, out var value) && Enum.GetNames(Type).Contains(name) ? LuaValues.ToLua(value, Type) : throw Missing(name);

        const BindingFlags shared = BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy;
        if (Type.GetNestedType(name) is { } nested)
            return Of(nested);
        if (Type.GetField(name, shared) is { } field)
            return LuaValues.ToLua(field.GetValue(null), field.FieldType);
        if (Type.GetProperty(name, shared) is { } property)
            return LuaValues.ToLua(property.GetValue(null, BindingFlags.DoNotWrapExceptions, null, null, null), property.PropertyType);

        var methods = Type.GetMethods(shared).Where(method => method.Name == name).ToList();
        return methods.Count == 0
            ? throw Missing(name)
            : new LuaBoundMethod(Type, name, [], methods);
    }

    protected override bool OnNewIndex(object key, object value)
        => throw new InvalidOperationException($"{Type.Name} is a type of the SDK's, so {key} cannot be set on it");

    private MissingMemberException Missing(object key)
        => new($"{Type.Name} has no {key}{LuaNames.Closest(key as string, Type.IsEnum ? Enum.GetNames(Type) : Type.GetMembers(BindingFlags.Public | BindingFlags.Static).Select(member => member.Name))}");
}

/// <summary>What a message about a mistyped name offers in its place.</summary>
internal static class LuaNames
{
    /// <summary>", did you mean X?" for a name that differs in a few letters, else nothing.</summary>
    public static string Closest(string? name, IEnumerable<string> names)
    {
        if (string.IsNullOrEmpty(name))
            return "";

        var best = names.Distinct().Select(one => (Name: one, Distance: Distance(name.ToLowerInvariant(), one.ToLowerInvariant())))
            .OrderBy(one => one.Distance).ThenBy(one => one.Name, StringComparer.Ordinal).FirstOrDefault();
        return best.Name is not null && best.Distance <= (name.Length <= 3 ? 1 : Math.Max(2, name.Length / 3)) ? $", did you mean {best.Name}?" : "";
    }

    private static int Distance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var corner = row[0];
            row[0] = i;
            for (var j = 1; j <= b.Length; j++)
                (corner, row[j]) = (row[j], Math.Min(Math.Min(row[j], row[j - 1]) + 1, corner + (a[i - 1] == b[j - 1] ? 0 : 1)));
        }

        return row[^1];
    }
}
