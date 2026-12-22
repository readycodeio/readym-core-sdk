using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace ReadyM.Abi.LuaContracts;

/// <summary>
/// The schema as a file any tool can write and read: the neutral form between a language's front end and another's
/// back end, which a mod may ship as <c>server/shapes.json</c>:
/// <code>
/// { "structs": [ { "name": "TestMod3.Vector3", "fields": [ { "name": "x", "kind": "f32" } ] } ],
///   "enums":   [ { "name": "TestMod3.Team", "values": [ { "name": "red", "value": 1 } ] } ],
///   "shapes":  [ { "name": "TestMod3.Flag", "fields": [ { "name": "team", "kind": "TestMod3.Team" } ] } ] }
/// </code>
/// Each of the three lists may be left out. A member this version does not know is an error, never skipped: a file
/// written for a later version would otherwise be half read.
/// </summary>
#if RM_GENERATOR
internal
#else
public
#endif
static class ShapeSchemaJson
{
    public static string Write(SchemaSet schema)
    {
        var sb = new StringBuilder("{");
        var lists = 0;

        void List<T>(string name, IReadOnlyList<T> items, Func<T, string> one)
        {
            if (items.Count == 0)
                return;

            sb.Append(lists++ == 0 ? "\n" : ",\n").Append("  \"").Append(name).Append("\": [\n");
            sb.Append(string.Join(",\n", items.Select(i => "    " + one(i)))).Append("\n  ]");
        }

        static string Fields(IEnumerable<ShapeField> fields) =>
            string.Join(", ", fields.Select(f => $"{{ \"name\": \"{f.Name}\", \"kind\": \"{ShapeLayout.DeclaredKind(f)}\" }}"));

        List("structs", schema.Structs, s => $"{{ \"name\": \"{s.Name}\", \"fields\": [{Fields(s.Fields)}] }}");
        List("enums", schema.Enums, e =>
            $"{{ \"name\": \"{e.Name}\", \"values\": [{string.Join(", ", e.Values.Select(v => $"{{ \"name\": \"{v.Name}\", \"value\": {v.Value.ToString(CultureInfo.InvariantCulture)} }}"))}] }}");
        List("shapes", schema.Shapes, s => $"{{ \"name\": \"{s.Name}\", \"fields\": [{Fields(s.Fields)}] }}");

        return sb.Append(lists == 0 ? "}" : "\n}").ToString();
    }

    /// <summary>What <see cref="Write"/> produces, in any spacing and member order. Anything else is an error, never a guess.</summary>
    public static SchemaSet Read(string json, out IReadOnlyList<LuaContractError> errors)
    {
        var problems = new List<LuaContractError>();
        errors = problems;
        var shapes = new List<ShapeSchema>();
        var structs = new List<StructSchema>();
        var enums = new List<EnumSchema>();

        var document = MiniJson.Parse(json, out var error, out var errorLine);
        if (document is null)
        {
            problems.Add(new LuaContractError(errorLine, $"The schema file is not JSON: {error}"));
            return SchemaSet.Empty;
        }

        if (document.Object is not { } root)
        {
            problems.Add(new LuaContractError(document.Line, "A schema file is an object of \"structs\", \"enums\" and \"shapes\", each a list"));
            return SchemaSet.Empty;
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var member in root)
        {
            if (member.Key is not ("structs" or "enums" or "shapes"))
            {
                problems.Add(new LuaContractError(member.Value.Line, $"A schema file holds \"structs\", \"enums\" and \"shapes\", not \"{member.Key}\""));
                continue;
            }

            if (member.Value.Array is not { } items)
            {
                problems.Add(new LuaContractError(member.Value.Line, $"\"{member.Key}\" is a list"));
                continue;
            }

            var label = member.Key == "structs" ? "Struct" : member.Key == "enums" ? "Enum" : "Shape";
            var inner = member.Key == "enums" ? "values" : "fields";
            var second = member.Key == "enums" ? "value" : "kind";
            foreach (var item in items)
            {
                if (Members(item, "name", inner) is not { } declaration || declaration[0].Text is not { } name || declaration[1].Array is not { } entries)
                {
                    problems.Add(new LuaContractError(item.Line, $"One of the \"{member.Key}\" is not {{ \"name\": ..., \"{inner}\": [ ... ] }}"));
                    continue;
                }

                if (SchemaNames.DottedProblem(label, name) is { } nameProblem)
                {
                    problems.Add(new LuaContractError(item.Line, nameProblem));
                    continue;
                }

                if (!names.Add(name))
                {
                    problems.Add(new LuaContractError(item.Line, $"{label} {name} is declared twice"));
                    continue;
                }

                var pairs = new List<(string Key, string Value, int Line)>();
                var ok = true;
                foreach (var entry in entries)
                {
                    var pair = Members(entry, "name", second);
                    var value = pair is null ? null
                        : member.Key != "enums" ? pair[1].Text
                        : pair[1].Value is double number && number == Math.Floor(number) ? number.ToString("0", CultureInfo.InvariantCulture) : null;
                    if (pair is null || pair[0].Text is not { } key || value is null)
                    {
                        problems.Add(new LuaContractError(entry.Line, $"{label} {name}: one of its {inner} is not {{ \"name\": ..., \"{second}\": ... }}"));
                        ok = false;
                        continue;
                    }

                    pairs.Add((key, value, entry.Line));
                }

                if (!ok)
                    continue;

                switch (member.Key)
                {
                    case "enums" when SchemaNames.Values(label, name, pairs, problems) is { } values:
                        enums.Add(new EnumSchema(name, values, item.Line));
                        break;
                    case "structs" when SchemaNames.Fields(label, name, pairs, problems) is { } fields:
                        structs.Add(new StructSchema(name, fields, item.Line));
                        break;
                    case "shapes" when SchemaNames.Fields(label, name, pairs, problems) is { } fields:
                        shapes.Add(new ShapeSchema(name, fields, item.Line));
                        break;
                }
            }
        }

        return new SchemaSet(shapes, structs, enums);
    }

    // The two members of an object that has exactly those two; null for anything else
    private static MiniJson.Node[]? Members(MiniJson.Node node, string first, string second) =>
        node.Object is { Count: 2 } members && members.TryGetValue(first, out var a) && members.TryGetValue(second, out var b) ? [a, b] : null;
}
