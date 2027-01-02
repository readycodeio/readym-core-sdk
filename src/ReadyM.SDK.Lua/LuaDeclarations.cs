using System.Reflection;
using Neo.IronLua;
using ReadyM.SDK.Attributes;

namespace ReadyM.SDK.Lua;

/// <summary>A type a script declares. The C# type exists once the mod is built, before the game calls the script.</summary>
public abstract class LuaDeclared(string name) : LuaTable, IReflectableType
{
    public string Name { get; } = name;

    internal Type? Type { get; set; }

    TypeInfo IReflectableType.GetTypeInfo() => LuaReading.TypeOf(this, Name).GetTypeInfo();

    public override string ToString() => Name;

    internal LuaBindings Bindings { get; set; } = null!;

    protected override object OnIndex(object key) => Bindings.TypeTable(LuaReading.TypeOf(this, Name))[key];

    protected override LuaResult OnCall(object[] args)
    {
        if (args is not [LuaTable members] || this is LuaEnum)
            throw new ArgumentException($"{Name} takes a table of fields");
        var type = LuaReading.TypeOf(this, Name);
        return new LuaResult(Bindings.ToLua(Bindings.FromTable(members, type), type));
    }
}

public sealed class LuaEnum : LuaDeclared
{
    internal LuaEnum(string name, LuaTable values) : base(name)
    {
        if (values.Members.Count != 0 || values.ArrayList.Count == 0)
            throw new ArgumentException($"{name} takes a sequence of enum names");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        Names = [.. values.ArrayList.Select(value =>
            value is string member && LuaReading.Identifier(member) && seen.Add(member)
                ? member : throw new ArgumentException($"Invalid or duplicate name {value} in {name}"))];
    }

    internal string[] Names { get; }
}

/// <summary>A game event.</summary>
public sealed class LuaEvent : LuaDeclared
{
    internal LuaEvent(string name, EventScope? scope, Replication replication, IReadOnlyList<LuaMember> members) : base(name)
        => (Scope, Replication, Fields) = (scope, replication, members);

    internal object? Reject { get; init; }

    internal EventScope? Scope { get; }

    internal Replication Replication { get; }

    internal IReadOnlyList<LuaMember> Fields { get; }
}

public sealed class LuaShape : LuaDeclared
{
    internal LuaShape(string name, bool mixin, IReadOnlyList<LuaMember> fields) : base(name)
        => (Mixin, Fields) = (mixin, fields);

    internal bool Mixin { get; }
    internal IReadOnlyList<LuaMember> Fields { get; }
    internal bool Networked { get; init; }
    internal bool Scope { get; init; }
    internal Replication? Replication { get; init; }
    internal Delivery? Delivery { get; init; }
    internal object? Extends { get; init; }
    internal object? IncludeArchetype { get; init; }
    internal LuaInclude[] Includes { get; init; } = [];
    internal object[] Tags { get; init; } = [];
}

internal sealed class LuaStruct(string name, IReadOnlyList<LuaMember> fields) : LuaDeclared(name)
{
    internal IReadOnlyList<LuaMember> Fields => fields;
}

internal sealed record LuaContainer(object Element, object? Key = null);
internal sealed record LuaInclude(object Type, string? Prefix);
internal sealed record LuaFieldOptions(bool Index, bool Predictable, (float Min, float Max, int Bits)? Quantize, int? Angle, bool Half);
internal sealed record LuaMember(string Name, object Type, string? Role, LuaFieldOptions? Options = null);

/// <summary>Reads what a script passes to a declaration, and says which of it is wrong.</summary>
internal static class LuaReading
{
    private static readonly Dictionary<string, Type> Simple = new(StringComparer.Ordinal)
    {
        ["byte"] = typeof(byte), ["uint"] = typeof(uint), ["bool"] = typeof(bool), ["int"] = typeof(int), ["long"] = typeof(long), ["float"] = typeof(float),
        ["double"] = typeof(double), ["string"] = typeof(string),
    };

    public static LuaEvent Event(string name, LuaTable options)
    {
        Options(name, options, "Scope", "Replication", "Policy", "Reject", "Fields", "Subject", "Target", "Area", "Cell");
        if (options["Replication"] != null && options["Policy"] != null)
            throw new ArgumentException($"{name}: specify either Replication or the legacy Policy option, not both");
        var roles = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var role in new[] { "Subject", "Target", "Area", "Cell" })
        {
            if (options[role] is null)
                continue;
            if (options[role] is not string member || !roles.TryAdd(member, role))
                throw new ArgumentException($"{name}.{role} must name a field without another role");
        }

        var members = Members(name, options, roles);
        if (roles.Keys.FirstOrDefault(role => members.All(member => member.Name != role)) is { } unknown)
            throw new ArgumentException($"event {name}: {unknown} is not one of its fields");

        var replication = options["Policy"] is { } policy ? LegacyReplication(name, policy)
            : Named<Replication>(options["Replication"], $"event {name}: replication");
        EventScope? scope = replication == Replication.None && options["Scope"] is null
            ? null : Named<EventScope>(options["Scope"], $"event {name}: scope");
        return new LuaEvent(name, scope, replication, members)
        {
            Reject = options["Reject"] switch
            {
                null => null,
                LuaDeclared declared => declared,
                var value => TypeOf(value, $"{name}.Reject"),
            },
        };
    }

    // The old Policy values have different ordinals from Replication.
#pragma warning disable CS0618
    private static Replication LegacyReplication(string name, object value)
        => Named<Policy>(value, $"event {name}: policy") switch
        {
            Policy.Anyone => Replication.Anyone,
            Policy.SubjectOwner => Replication.OwnershipBased,
            Policy.AreaMaster or Policy.CellMaster => Replication.MasterClientBased,
            Policy.ServerAuthoritative => Replication.ServerAuthoritative,
            _ => throw new ArgumentException($"{name}: unsupported event policy {value}"),
        };
#pragma warning restore CS0618

    public static LuaShape Shape(string name, LuaTable options, bool mixin)
    {
        if (mixin)
            Options(name, options, "Fields", "Replication", "Delivery", "Extends");
        else
            Options(name, options, "Fields", "Replication", "Delivery", "Scope", "Networked", "Include", "IncludeArchetype", "Tags");

        return new LuaShape(name, mixin, Members(name, options, [], shape: true))
        {
            Networked = Flag(options, "Networked", name, true),
            Scope = Flag(options, "Scope", name),
            Replication = mixin || options["Replication"] != null ? Named<Replication>(options["Replication"], $"{name}.Replication") : null,
            Delivery = options["Delivery"] is { } delivery ? Named<Delivery>(delivery, $"{name}.Delivery") : null,
            Extends = options["Extends"] is { } target ? Reference(target, $"{name}.Extends") : null,
            IncludeArchetype = options["IncludeArchetype"] is { } parent ? Reference(parent, $"{name}.IncludeArchetype") : null,
            Includes = [.. Sequence(options["Include"], $"{name}.Include").Select(value => Include(name, value))],
            Tags = [.. Sequence(options["Tags"], $"{name}.Tags").Select(tag => Reference(tag, $"{name}.Tags"))],
        };
    }

    private static LuaInclude Include(string name, object value)
    {
        var what = $"{name}.Include";
        if (value is LuaTable table && value.GetType() == typeof(LuaTable))
        {
            NamedOptions(what, table, "Prefix");
            if (table.ArrayList.Count != 1 || table["Prefix"] is not string prefix || !Identifier(prefix))
                throw new ArgumentException($"{what} takes a type and a valid Prefix");
            return new(Reference(table[1], what), prefix);
        }
        return new(Reference(value, what), null);
    }

    public static LuaStruct Struct(string name, LuaTable options)
    {
        Options(name, options, "Fields");
        return new LuaStruct(name, Members(name, options, []));
    }

    internal static bool Identifier(string name) =>
        Microsoft.CodeAnalysis.CSharp.SyntaxFacts.IsValidIdentifier(name)
        && Microsoft.CodeAnalysis.CSharp.SyntaxFacts.GetKeywordKind(name) == Microsoft.CodeAnalysis.CSharp.SyntaxKind.None;

    private static void Options(string name, LuaTable table, params string[] allowed)
    {
        if (table.GetType() != typeof(LuaTable) || table.ArrayList.Count != 0)
            throw new ArgumentException($"{name} takes a table of named options");
        NamedOptions(name, table, allowed);
    }

    private static void NamedOptions(string name, LuaTable table, params string[] allowed)
    {
        if (table.Members.Keys.FirstOrDefault(key => !allowed.Contains(key)) is { } unknown)
            throw new ArgumentException($"{name}: unknown option {unknown}");
    }

    private static IEnumerable<object> Sequence(object? value, string what) => value switch
    {
        null => [],
        LuaTable table when table.GetType() == typeof(LuaTable) && table.Members.Count == 0 => table.ArrayList,
        _ => throw new ArgumentException($"{what} takes a sequence"),
    };

    private static bool Flag(LuaTable options, string key, string name, bool fallback = false)
        => options[key] is null ? fallback : options[key] is bool flag ? flag
            : throw new ArgumentException($"{name}.{key} takes a boolean");

    internal static object Reference(object? value, string what)
        => value is LuaDeclared declared ? declared : TypeOf(value, what);

    // Keep a deterministic order for both sides of the network.
    private static List<LuaMember> Members(string name, LuaTable options, Dictionary<string, string> roles, bool shape = false)
    {
        if (options["Fields"] is null)
            return [];
        if (options["Fields"] is not LuaTable fields || fields.GetType() != typeof(LuaTable) || fields.ArrayList.Count != 0)
            throw new ArgumentException($"{name}.Fields takes a table of named fields");

        var result = new List<LuaMember>();
        foreach (var (key, value) in fields.Members.OrderBy(field => field.Key, StringComparer.Ordinal))
        {
            var what = $"{name}.{key}";
            if (!Identifier(key))
                throw new ArgumentException($"Invalid field name {what}");
            object type = value;
            LuaFieldOptions? flags = null;
            if (shape && value.GetType() == typeof(LuaTable))
            {
                var field = (LuaTable)value;
                if (field.ArrayList.Count != 1)
                    throw new ArgumentException($"{what} takes one type followed by field options");
                type = field[1];
                flags = FieldOptions(field, what);
            }
            result.Add(new LuaMember(key, shape && type is LuaContainer ? type : Reference(type, what), roles.GetValueOrDefault(key), flags));
        }
        return result;
    }

    private static LuaFieldOptions FieldOptions(LuaTable field, string what)
    {
        NamedOptions(what, field, "Index", "Predictable", "Quantize", "QuantizeAngle", "HalfPrecision");
        var half = Flag(field, "HalfPrecision", what);
        int? angle = field["QuantizeAngle"] is { } bits ? Bits(bits, angle: true) : null;
        (float, float, int)? quantize = null;
        if (field["Quantize"] is { } range)
        {
            if (Sequence(range, what).ToArray() is not [var a, var b, var count]
                || !LuaBindings.TryNumber(a, typeof(float), out var min) || min is not float low || !float.IsFinite(low)
                || !LuaBindings.TryNumber(b, typeof(float), out var max) || max is not float high || !float.IsFinite(high) || low >= high)
                throw new ArgumentException($"{what}.Quantize takes a minimum, a larger maximum and a bit count");
            quantize = (low, high, Bits(count));
        }
        if (half && (angle != null || quantize != null) || angle != null && quantize != null)
            throw new ArgumentException($"{what} takes only one precision option");
        return new(Flag(field, "Index", what), Flag(field, "Predictable", what), quantize, angle, half);

        int Bits(object value, bool angle = false)
        {
            if (LuaBindings.TryNumber(value, typeof(int), out var converted) && converted is int n
                && (n is 8 or 16 || (!angle && n == 24)))
                return n;
            throw new ArgumentException($"{what} requires {(angle ? "8 or 16" : "8, 16 or 24")} bits");
        }
    }

    public static T Named<T>(object? value, string what) where T : struct, Enum
        => LuaBindings.Unwrap(value) is T direct && Enum.IsDefined(direct) ? direct
            : throw new ArgumentException($"{what} is one of {string.Join(", ", Enum.GetNames<T>())}, got {value ?? "nil"}");

    public static Type TypeOf(object? value, string what) => value switch
    {
        string name when Simple.TryGetValue(name, out var simple) => simple,
        LuaDeclared { Type: { } built } => built,
        LuaDeclared early => throw new InvalidOperationException($"{what}: {early.Name} exists once common.lua has run, so not while it runs"),
        LuaType { Type: { } type } => type,
        LuaTypeTable { Type: var type } => type,
        LuaType missing => throw new ArgumentException($"{what}: no loaded mod has the type {missing.FullName}"),
        _ => throw new ArgumentException($"{what} is a type, such as \"int\" or Player, got {value ?? "nil"}"),
    };
}
