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
    public static readonly SchemaTypes None = new();

    private readonly Dictionary<string, StructSchema> _structs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, EnumSchema> _enums = new(StringComparer.Ordinal);

    private SchemaTypes()
    {
    }

    public StructSchema? Struct(string? name) => name is not null && _structs.TryGetValue(name, out var found) ? found : null;

    public EnumSchema? Enum(string? name) => name is not null && _enums.TryGetValue(name, out var found) ? found : null;

    public IEnumerable<StructSchema> Structs => _structs.Values;

    public IEnumerable<EnumSchema> Enums => _enums.Values;

    /// <summary>
    /// The types of all the sets together. A problem names the declaration it is in: a type name declared twice, a field
    /// whose type nobody declares, a struct that holds itself. A declaration with a problem must not be laid out.
    /// </summary>
    public static SchemaTypes Resolve(IEnumerable<SchemaSet> sets, out IReadOnlyList<(string Declaration, string Message)> problems)
    {
        var types = new SchemaTypes();
        var found = new List<(string, string)>();
        problems = found;
        var all = sets.ToList();
        var unusable = new HashSet<string>(StringComparer.Ordinal);   // what has no layout; a name declared twice keeps its first

        foreach (var set in all)
        {
            foreach (var declared in set.Structs)
            {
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

        foreach (var (owner, what, fields) in all.SelectMany(s => s.Structs.Select(d => (d.Name, "Struct", d.Fields)).Concat(s.Shapes.Select(d => (d.Name, "Shape", d.Fields)))))
        {
            foreach (var field in fields.Where(f => f.Kind == ShapeKind.Named && types.Struct(f.Type) is null && types.Enum(f.Type) is null))
            {
                found.Add((owner, $"{what} {owner}: field {field.Name} is a {field.Type}, a type nothing here declares"));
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
            foreach (var (owner, what, fields) in all.SelectMany(s => s.Structs.Select(d => (d.Name, "Struct", d.Fields)).Concat(s.Shapes.Select(d => (d.Name, "Shape", d.Fields)))))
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

        return types;
    }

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
