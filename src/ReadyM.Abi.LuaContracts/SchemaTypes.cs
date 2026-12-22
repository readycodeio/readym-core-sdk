using System;
using System.Collections.Generic;
using System.Linq;

namespace ReadyM.Abi.LuaContracts;

/// <summary>
/// Every struct and enum in reach, by name, whichever mod or file declared it: what a field's type name is looked up
/// in, by the layout rule and by every back end.
/// </summary>
#if RM_GENERATOR
internal
#else
public
#endif
sealed class SchemaTypes
{
    /// <summary>Nothing but what the core declares.</summary>
    public static readonly SchemaTypes None = Resolve([], out _);

    private readonly Dictionary<string, StructSchema> _structs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, EnumSchema> _enums = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MixinSchema> _mixins = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ShapeSchema> _shapes = new(StringComparer.Ordinal);
    private readonly List<ExtendSchema> _extends = [];

    private SchemaTypes()
    {
    }

    public StructSchema? Struct(string? name) => name is not null && _structs.TryGetValue(name, out var found) ? found : null;

    public EnumSchema? Enum(string? name) => name is not null && _enums.TryGetValue(name, out var found) ? found : null;

    public IEnumerable<StructSchema> Structs => _structs.Values;

    public IEnumerable<EnumSchema> Enums => _enums.Values;

    public MixinSchema? Mixin(string? name) => name is not null && _mixins.TryGetValue(name, out var found) ? found : null;

    public IEnumerable<MixinSchema> Mixins => _mixins.Values;

    /// <summary>A shape by its name, for the one another is built on.</summary>
    public ShapeSchema? Shape(string? name) => name is not null && _shapes.TryGetValue(name, out var found) ? found : null;

    /// <summary>The mixins mods added to the shape itself, each once, in the order they were read.</summary>
    public IEnumerable<ExtendSchema> ExtensionsOf(string shape) => _extends.Where(e => e.Shape == shape).GroupBy(e => e.Mixin).Select(g => g.First());

    /// <summary>
    /// The types of all the sets together. A problem names the declaration it is in: a type name declared twice, a field
    /// whose type nobody declares, a struct that holds itself, an include that names no mixin, two fields a shape would
    /// show under one name, a name under the core's <c>ReadyM</c>. A declaration with a problem must not be laid out.
    /// The core's own types are always among them.
    /// </summary>
    public static SchemaTypes Resolve(IEnumerable<SchemaSet> sets, out IReadOnlyList<(string Declaration, string Message)> problems)
    {
        var types = new SchemaTypes();
        var found = new List<(string, string)>();
        problems = found;
        var all = sets.ToList();
        foreach (var core in CoreSchema.Types.Structs)
            types._structs.Add(core.Name, core);

        foreach (var name in all.Where(s => !s.Core).SelectMany(s => s.Shapes.Select(d => d.Name).Concat(s.Structs.Select(d => d.Name)).Concat(s.Enums.Select(d => d.Name)).Concat(s.Mixins.Select(d => d.Name)))
                     .Where(n => n.StartsWith(CoreSchema.Prefix, StringComparison.Ordinal)).Distinct())
            found.Add((name, $"{name}: names under ReadyM are the core's"));
        var unusable = new HashSet<string>(StringComparer.Ordinal);   // what has no layout; a name declared twice keeps its first

        foreach (var set in all)
        {
            foreach (var declared in set.Mixins)
            {
                if (types._mixins.ContainsKey(declared.Name))
                    found.Add((declared.Name, $"The mixin {declared.Name} is declared twice"));
                else
                    types._mixins.Add(declared.Name, declared);
            }

            foreach (var declared in set.Structs)
            {
                if (declared.Name.StartsWith(CoreSchema.Prefix, StringComparison.Ordinal) && !set.Core)
                    continue;

                if (types._structs.ContainsKey(declared.Name) || types._enums.ContainsKey(declared.Name))
                    found.Add((declared.Name, $"The type {declared.Name} is declared twice"));
                else
                    types._structs.Add(declared.Name, declared);
            }

            foreach (var declared in set.Enums)
            {
                if (types._structs.ContainsKey(declared.Name) || types._enums.ContainsKey(declared.Name))
                    found.Add((declared.Name, $"The type {declared.Name} is declared twice"));
                else
                    types._enums.Add(declared.Name, declared);
            }
        }

        foreach (var shape in all.SelectMany(s => s.Shapes))
        {
            if (!types._shapes.ContainsKey(shape.Name))
                types._shapes.Add(shape.Name, shape);
        }

        // An index takes a whole number, an enum or a string
        foreach (var (owner, what, fields) in all.SelectMany(s => s.Mixins.Select(d => (d.Name, "Mixin", d.Fields)).Concat(s.Shapes.Select(d => (d.Name, "Shape", d.Fields)))))
        {
            foreach (var field in fields.Where(f => f.Indexed && (f.Kind is ShapeKind.Bool or ShapeKind.F32 or ShapeKind.F64 || f.Kind == ShapeKind.Named && types.Struct(f.Type) is not null)))
            {
                found.Add((owner, $"{what} {owner}: field {field.Name} cannot be indexed: an index takes a whole number, an enum or a string"));
                unusable.Add(owner);
            }
        }

        foreach (var (owner, what, fields) in all.SelectMany(s => s.Structs.Select(d => (d.Name, "Struct", d.Fields)).Concat(s.Mixins.Select(d => (d.Name, "Mixin", d.Fields))).Concat(s.Shapes.Select(d => (d.Name, "Shape", d.Fields)))))
        {
            foreach (var field in fields.Where(f => f.Kind == ShapeKind.Named && types.Struct(f.Type) is null && types.Enum(f.Type) is null))
            {
                found.Add((owner, $"{what} {owner}: field {field.Name} is a {field.Type}, a type nothing here declares"));
                unusable.Add(owner);
            }
        }

        // A struct stored in the server's own type has no layout of the one rule: only what is stored there too holds it
        foreach (var (owner, what, fields) in all.SelectMany(s => s.Structs.Where(d => d.Stored is null).Select(d => (d.Name, "Struct", d.Fields))
                     .Concat(s.Mixins.Where(d => d.Stored is null).Select(d => (d.Name, "Mixin", d.Fields)))
                     .Concat(s.Shapes.Where(d => d.Stored is null).Select(d => (d.Name, "Shape", d.Fields)))))
        {
            foreach (var field in fields.Where(f => f.Kind == ShapeKind.Named && types.Struct(f.Type) is { Stored: not null }))
            {
                found.Add((owner, $"{what} {owner}: field {field.Name} is a {field.Type}, which is stored in the server's own type and can be held only by what is stored there too"));
                unusable.Add(owner);
            }
        }

        foreach (var declared in types._structs.Values.Where(d => types.Holds(d, d.Name, [])))
        {
            found.Add((declared.Name, $"Struct {declared.Name} holds itself, so it has no size"));
            unusable.Add(declared.Name);
        }

        // A shape or struct holding a struct with a problem has one too: it cannot be laid out
        bool grew;
        do
        {
            grew = false;
            foreach (var (owner, what, fields) in all.SelectMany(s => s.Structs.Select(d => (d.Name, "Struct", d.Fields)).Concat(s.Mixins.Select(d => (d.Name, "Mixin", d.Fields))).Concat(s.Shapes.Select(d => (d.Name, "Shape", d.Fields)))))
            {
                if (unusable.Contains(owner))
                    continue;

                if (fields.FirstOrDefault(f => f.Kind == ShapeKind.Named && types.Struct(f.Type) is not null && unusable.Contains(f.Type!)) is { } field)
                {
                    unusable.Add(owner);
                    found.Add((owner, $"{what} {owner}: field {field.Name} is a {field.Type}, which cannot be used"));
                    grew = true;
                }
            }
        } while (grew);

        // A base is a shape, and no shape is built on itself
        foreach (var shape in all.SelectMany(s => s.Shapes).Where(s => s.Base is not null && !unusable.Contains(s.Name)))
        {
            var seen = new HashSet<string>(StringComparer.Ordinal) { shape.Name };
            for (var at = shape.Base; at is not null; at = types.Shape(at)!.Base)
            {
                if (types.Shape(at) is null)
                {
                    found.Add((shape.Name, $"Shape {shape.Name} is built on {at}, a shape nothing here declares"));
                    unusable.Add(shape.Name);
                    break;
                }

                if (!seen.Add(at))
                {
                    found.Add((shape.Name, $"Shape {shape.Name} is built on itself"));
                    unusable.Add(shape.Name);
                    break;
                }
            }
        }

        // An extension names a shape and a mixin; one that names neither is its own problem, under the shape's name
        var pending = new List<ExtendSchema>();
        foreach (var extend in all.SelectMany(s => s.Extends))
        {
            if (types.Shape(extend.Shape) is null)
                found.Add((extend.Mixin, $"{extend.Mixin} extends {extend.Shape}, a shape nothing here declares"));
            else if (types.Mixin(extend.Mixin) is null)
                found.Add((extend.Shape, $"{extend.Shape} is extended with {extend.Mixin}, a mixin nothing here declares"));
            else if (unusable.Contains(extend.Shape) || unusable.Contains(extend.Mixin))
                found.Add((extend.Mixin, $"{extend.Mixin} extends {extend.Shape}, and one of the two cannot be used"));
            else
                pending.Add(extend);
        }

        // Includes: each names a mixin that can be used, and nothing the shape shows has two meanings
        foreach (var shape in all.SelectMany(s => s.Shapes).Where(s => !unusable.Contains(s.Name)))
        {
            var shown = new HashSet<string>(shape.Fields.Select(f => f.Name), StringComparer.Ordinal);
            var included = new HashSet<string>(StringComparer.Ordinal);
            foreach (var include in shape.Includes)
            {
                if (types.Mixin(include.Mixin) is not { } mixin)
                    found.Add((shape.Name, $"Shape {shape.Name} includes {include.Mixin}, a mixin nothing here declares"));
                else if (unusable.Contains(mixin.Name))
                    found.Add((shape.Name, $"Shape {shape.Name} includes {include.Mixin}, which cannot be used"));
                else if (!included.Add(mixin.Name))
                    found.Add((shape.Name, $"Shape {shape.Name} includes {include.Mixin} twice: an entity holds a mixin once"));
                else if (mixin.Fields.FirstOrDefault(f => !shown.Add(Shown(include, f))) is { } clash)
                    found.Add((shape.Name, $"Shape {shape.Name} would show two fields as {Shown(include, clash)}: include {include.Mixin} with a prefix"));
            }
        }

        // What extends a shape shows on it. One whose field would take a name the shape shows already is refused, so that
        // a shape is never changed by who extends it: the one extending is told to give a prefix
        foreach (var extend in pending)
        {
            var shape = types.Shape(extend.Shape)!;
            var mixin = types.Mixin(extend.Mixin)!;
            if (shape.Includes.Any(i => types.Mixin(i.Mixin) is null || unusable.Contains(i.Mixin)) || unusable.Contains(shape.Name))
                continue;

            var shown = new HashSet<string>(ShapeLayout.ComponentsOf(shape, types).SelectMany(c => c.ShownAs), StringComparer.Ordinal);
            var as_ = new IncludeSchema(extend.Mixin, extend.Prefix);
            if (mixin.Fields.FirstOrDefault(f => shown.Contains(Shown(as_, f))) is { } clash)
                found.Add((extend.Mixin, $"{extend.Mixin} extends {extend.Shape}, which shows a field {Shown(as_, clash)} already: extend it with a prefix"));
            else
                types._extends.Add(extend);
        }

        return types;
    }

    /// <summary>A mixin's field as a shape that includes it shows it.</summary>
    public static string Shown(IncludeSchema include, ShapeField field) => include.Prefix.Length == 0 ? field.Name : include.Prefix + "_" + field.Name;

    private bool Holds(StructSchema declared, string name, HashSet<string> seen)
    {
        if (!seen.Add(declared.Name))
            return false;

        foreach (var field in declared.Fields)
        {
            if (field.Kind != ShapeKind.Named || Struct(field.Type) is not { } inner)
                continue;

            if (inner.Name == name || Holds(inner, name, seen))
                return true;
        }

        return false;
    }
}
