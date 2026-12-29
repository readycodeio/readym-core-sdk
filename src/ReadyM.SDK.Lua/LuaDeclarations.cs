using Neo.IronLua;
using ReadyM.SDK.Attributes;

namespace ReadyM.SDK.Lua;

/// <summary>A type a script declares. The C# type exists once the mod is built, before the game calls the script.</summary>
public abstract class LuaDeclared(string name) : LuaTable
{
    public string Name { get; } = name;

    internal Type? Type { get; set; }

    public override string ToString() => Name;

    protected override object OnIndex(object key) => LuaTypeTable.Of(LuaReading.TypeOf(this, Name))[key];

    protected override LuaResult OnCall(object[] args)
    {
        if (args is not [LuaTable members] || this is LuaEnum)
            throw new ArgumentException($"{Name} takes a table of fields");
        return new LuaResult(LuaValues.ToLua(LuaValues.FromTable(members, LuaReading.TypeOf(this, Name))));
    }
}

public sealed class LuaEnum(string name, LuaTable values) : LuaDeclared(name)
{
    internal string[] Values { get; } = [.. values.ArrayList.Select(value =>
        value is string member && Microsoft.CodeAnalysis.CSharp.SyntaxFacts.IsValidIdentifier(member)
            ? member : throw new ArgumentException($"Invalid name in {name}"))];
}

/// <summary>A networked event.</summary>
public sealed class LuaEvent : LuaDeclared
{
    internal LuaEvent(string name, EventScope scope, Policy policy, IReadOnlyList<LuaMember> members) : base(name)
        => (Scope, Policy, Members) = (scope, policy, members);

    internal object? Reject { get; init; }

    internal EventScope Scope { get; }

    internal Policy Policy { get; }

    internal IReadOnlyList<LuaMember> Members { get; }
}

/// <summary>An archetype with its own fields.</summary>
public sealed class LuaShape : LuaDeclared
{
    internal LuaShape(string name, bool networked, IReadOnlyList<LuaMember> members) : base(name)
        => (Networked, Members) = (networked, members);

    internal bool Networked { get; }

    internal IReadOnlyList<LuaMember> Members { get; }
}

/// <summary>One member of a declaration: its type, a C# one or one the script declares, and for an event's its role.</summary>
internal sealed record LuaMember(string Name, object Type, string? Role);

/// <summary>Reads what a script passes to a declaration, and says which of it is wrong.</summary>
internal static class LuaReading
{
    private static readonly Dictionary<string, Type> Simple = new(StringComparer.Ordinal)
    {
        ["bool"] = typeof(bool), ["int"] = typeof(int), ["long"] = typeof(long), ["float"] = typeof(float),
        ["double"] = typeof(double), ["string"] = typeof(string),
    };

    public static LuaEvent Event(string name, LuaTable options)
    {
        var roles = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var role in new[] { "subject", "target", "area", "cell" })
            if ((options[char.ToUpperInvariant(role[0]) + role[1..]] ?? options[role]) is string member)
                roles[member] = char.ToUpperInvariant(role[0]) + role[1..];

        var members = Members(name, options, roles);
        if (roles.Keys.FirstOrDefault(role => members.All(member => member.Name != role)) is { } unknown)
            throw new ArgumentException($"event {name}: {unknown} is not one of its fields");

        return new LuaEvent(name, Named<EventScope>(options["Scope"] ?? options["scope"], $"event {name}: scope"),
            Named<Policy>(options["Policy"] ?? options["policy"], $"event {name}: policy"), members)
        {
            Reject = options["Reject"] switch
            {
                null => null,
                LuaDeclared declared => declared,
                var value => TypeOf(value, $"{name}.Reject"),
            },
        };
    }

    public static LuaShape Shape(string name, LuaTable options)
        => new(name, options["networked"] is not false, Members(name, options, []));

    /// <summary>The members in name order: a Lua table has none of its own, and both sides must write the same bytes.</summary>
    private static List<LuaMember> Members(string name, LuaTable options, Dictionary<string, string> roles)
        => ((options["Fields"] ?? options["fields"]) as LuaTable ?? new LuaTable()).Members
            .OrderBy(field => field.Key, StringComparer.Ordinal)
            .Select(field => new LuaMember(
                field.Key,
                field.Value is LuaDeclared declared ? declared : TypeOf(field.Value, $"{name}.{field.Key}"),
                roles.GetValueOrDefault(field.Key)))
            .ToList();

    public static T Named<T>(object? value, string what) where T : struct, Enum
        => LuaValues.Unwrap(value) is T direct ? direct : value is string text && Enum.TryParse<T>(text.Replace("_", ""), ignoreCase: true, out var parsed)
            ? parsed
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
