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
///   "mixins":  [ { "name": "TestMod3.Guarded", "fields": [ { "name": "guards", "kind": "i32" } ] } ],
///   "shapes":  [ { "name": "TestMod3.Flag", "fields": [ { "name": "team", "kind": "TestMod3.Team" } ],
///                  "includes": [ { "mixin": "TestMod3.Guarded", "prefix": "" } ] } ] }
/// </code>
/// A shape or mixin bridged from the SDK before also says where it is stored today, and each of its fields in which
/// stored field: <c>"stored": "Some.Component"</c> on it, <c>"stored": "_hp"</c> on a field. A struct may be bridged the
/// same way, and a bridged number kept shifted says by how much: <c>"bias": 2</c>. The host's own file says <c>"core": true</c>.
/// Each of the four lists may be left out, and so may a shape's includes. A member this version does not know is an error, never skipped: a file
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
            string.Join(", ", fields.Select(f => $"{{ \"name\": \"{f.Name}\", \"kind\": \"{ShapeLayout.DeclaredKind(f)}\"{(f.Indexed ? ", \"index\": true" : "")}{(f.Stored is null ? "" : $", \"stored\": \"{f.Stored}\"")}{(f.Bias == 0 ? "" : $", \"bias\": {f.Bias.ToString(CultureInfo.InvariantCulture)}")} }}"));

        if (schema.Core)
            sb.Append(lists++ == 0 ? "\n" : ",\n").Append("  \"core\": true");
        List("structs", schema.Structs, s => $"{{ \"name\": \"{s.Name}\"{(s.Stored is null ? "" : $", \"stored\": \"{s.Stored}\"")}, \"fields\": [{Fields(s.Fields)}] }}");
        List("enums", schema.Enums, e =>
            $"{{ \"name\": \"{e.Name}\", \"values\": [{string.Join(", ", e.Values.Select(v => $"{{ \"name\": \"{v.Name}\", \"value\": {v.Value.ToString(CultureInfo.InvariantCulture)} }}"))}] }}");
        List("mixins", schema.Mixins, s => $"{{ \"name\": \"{s.Name}\"{(s.Stored is null ? "" : $", \"stored\": \"{s.Stored}\"")}, \"fields\": [{Fields(s.Fields)}] }}");
        List("shapes", schema.Shapes, s =>
            $"{{ \"name\": \"{s.Name}\"{(s.Stored is null ? "" : $", \"stored\": \"{s.Stored}\"")}, \"fields\": [{Fields(s.Fields)}]"
            + (s.Includes.Count == 0 ? "" : $", \"includes\": [{string.Join(", ", s.Includes.Select(i => $"{{ \"mixin\": \"{i.Mixin}\", \"prefix\": \"{i.Prefix}\" }}"))}]")
            + (s.Base is null ? "" : $", \"base\": \"{s.Base}\"") + " }");
        List("extends", schema.Extends, e => $"{{ \"shape\": \"{e.Shape}\", \"mixin\": \"{e.Mixin}\"{(e.Prefix.Length == 0 ? "" : $", \"prefix\": \"{e.Prefix}\"")} }}");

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
        var mixins = new List<MixinSchema>();
        var extends = new List<ExtendSchema>();

        var document = MiniJson.Parse(json, out var error, out var errorLine);
        if (document is null)
        {
            problems.Add(new LuaContractError(errorLine, $"The schema file is not JSON: {error}"));
            return SchemaSet.Empty;
        }

        if (document.Object is not { } root)
        {
            problems.Add(new LuaContractError(document.Line, "A schema file is an object of \"structs\", \"enums\", \"mixins\" and \"shapes\", each a list"));
            return SchemaSet.Empty;
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        var core = false;
        foreach (var member in root)
        {
            if (member.Key == "core" && member.Value.Value is bool said)
            {
                core = said;
                continue;
            }

            if (member.Key == "extends")
            {
                foreach (var entry in member.Value.Array ?? [])
                {
                    // A prefix is a third member, when the extension gives one
                    var prefix = entry.Object is { Count: 3 } prefixed && prefixed.TryGetValue("prefix", out var given) ? given.Text : "";
                    var bare = prefix is { Length: > 0 } ? new MiniJson.Node(entry.Object!.Where(m => m.Key != "prefix").ToDictionary(m => m.Key, m => m.Value), entry.Line) : entry;
                    if (prefix is not null && SchemaNames.PrefixProblem(prefix) is null
                        && Members(bare, "shape", "mixin") is { } pair && pair[0].Text is { } shape && pair[1].Text is { } mixin
                        && SchemaNames.DottedProblem("", shape) is null && SchemaNames.DottedProblem("", mixin) is null)
                        extends.Add(new ExtendSchema(shape, mixin, entry.Line, prefix));
                    else
                        problems.Add(new LuaContractError(entry.Line, "One of the \"extends\" is not { \"shape\": a dotted name, \"mixin\": a dotted name }, with a \"prefix\" in snake_case if it gives one"));
                }

                continue;
            }

            if (member.Key is not ("structs" or "enums" or "mixins" or "shapes"))
            {
                problems.Add(new LuaContractError(member.Value.Line, $"A schema file holds \"structs\", \"enums\", \"mixins\" and \"shapes\", not \"{member.Key}\""));
                continue;
            }

            if (member.Value.Array is not { } items)
            {
                problems.Add(new LuaContractError(member.Value.Line, $"\"{member.Key}\" is a list"));
                continue;
            }

            var label = member.Key == "structs" ? "Struct" : member.Key == "enums" ? "Enum" : member.Key == "mixins" ? "Mixin" : "Shape";
            var inner = member.Key == "enums" ? "values" : "fields";
            var second = member.Key == "enums" ? "value" : "kind";
            foreach (var item in items)
            {
                // A shape may name what it is built on, and carry its includes; a bridged one, or a mixin, where it is stored
                List<IncludeSchema>? includes = null;
                string? built = null;
                string? storedIn = null;
                var item2 = item;
                if (member.Key is "shapes" or "mixins" or "structs" && item.Object is { } withStored && withStored.TryGetValue("stored", out var storedNode))
                {
                    if (storedNode.Text is not { } storedName)
                    {
                        problems.Add(new LuaContractError(storedNode.Line, "\"stored\" is the full name of a component or of a stored type, or the empty text"));
                        continue;
                    }

                    storedIn = storedName;
                    item2 = new MiniJson.Node(withStored.Where(m => m.Key != "stored").ToDictionary(m => m.Key, m => m.Value), item.Line);
                }

                if (member.Key == "shapes" && item2.Object is { } withBase && withBase.TryGetValue("base", out var based))
                {
                    if (based.Text is not { } baseName || SchemaNames.DottedProblem("", baseName) is not null)
                    {
                        problems.Add(new LuaContractError(based.Line, "A shape's \"base\" is a shape's dotted name"));
                        continue;
                    }

                    built = baseName;
                    item2 = new MiniJson.Node(withBase.Where(m => m.Key != "base").ToDictionary(m => m.Key, m => m.Value), item.Line);
                }

                if (member.Key == "shapes" && item2.Object is { Count: 3 } withIncludes && withIncludes.TryGetValue("includes", out var listed))
                {
                    includes = [];
                    var good = listed.Array is not null;
                    foreach (var entry in listed.Array ?? [])
                    {
                        if (Members(entry, "mixin", "prefix") is { } pair && pair[0].Text is { } mixin && pair[1].Text is { } prefix
                            && SchemaNames.DottedProblem("", mixin) is null && SchemaNames.PrefixProblem(prefix) is null)
                            includes.Add(new IncludeSchema(mixin, prefix));
                        else
                            good = false;
                    }

                    if (!good)
                    {
                        problems.Add(new LuaContractError(listed.Line, "A shape's \"includes\" is a list of { \"mixin\": a dotted name, \"prefix\": snake_case or empty }"));
                        continue;
                    }

                    item2 = new MiniJson.Node(withIncludes.Where(m => m.Key != "includes").ToDictionary(m => m.Key, m => m.Value), item.Line);
                }

                if (Members(item2, "name", inner) is not { } declaration || declaration[0].Text is not { } name || declaration[1].Array is not { } entries)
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
                var indexedFields = new HashSet<string>();
                var storedFields = new Dictionary<string, string>();
                var biases = new Dictionary<string, int>();
                var ok = true;
                foreach (var entry in entries)
                {
                    // A field may say it is indexed, and a bridged one in which stored field it is
                    var indexed = member.Key != "enums" && entry.Object is { } three && three.TryGetValue("index", out var flag) && flag.Value is true;
                    var storedField = member.Key != "enums" && entry.Object is { } withPath && withPath.TryGetValue("stored", out var path) ? path.Text : null;
                    var bias = member.Key != "enums" && entry.Object is { } withBias && withBias.TryGetValue("bias", out var shift) && shift.Value is double by && by == Math.Floor(by) ? (int)by : 0;
                    var pair = Members(indexed || storedField is not null || bias != 0
                        ? new MiniJson.Node(entry.Object!.Where(m => m.Key is not ("index" or "stored" or "bias")).ToDictionary(m => m.Key, m => m.Value), entry.Line)
                        : entry, "name", second);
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
                    if (indexed)
                        indexedFields.Add(key);
                    if (storedField is not null)
                        storedFields[key] = storedField;
                    if (bias != 0)
                        biases[key] = bias;
                }

                if (!ok)
                    continue;

                ShapeField Placed(ShapeField f) => f with
                {
                    Indexed = indexedFields.Contains(f.Name),
                    Stored = storedFields.TryGetValue(f.Name, out var at) ? at : null,
                    Bias = biases.TryGetValue(f.Name, out var shifted) ? shifted : 0,
                };

                switch (member.Key)
                {
                    case "enums" when SchemaNames.Values(label, name, pairs, problems) is { } values:
                        enums.Add(new EnumSchema(name, values, item.Line));
                        break;
                    case "structs" when SchemaNames.Fields(label, name, pairs, problems) is { } fields:
                        structs.Add(new StructSchema(name, [.. fields.Select(Placed)], item.Line) { Stored = storedIn });
                        break;
                    case "mixins" when SchemaNames.Fields(label, name, pairs, problems) is { } fields:
                        mixins.Add(new MixinSchema(name, [.. fields.Select(Placed)], item.Line) { Stored = storedIn });
                        break;
                    case "shapes" when SchemaNames.Fields(label, name, pairs, problems) is { } fields:
                        shapes.Add(new ShapeSchema(name, [.. fields.Select(Placed)], item.Line)
                            { Includes = includes ?? [], Base = built, Stored = storedIn });
                        break;
                }
            }
        }

        return new SchemaSet(shapes, structs, enums) { Mixins = mixins, Extends = extends, Core = core };
    }

    // The two members of an object that has exactly those two; null for anything else
    private static MiniJson.Node[]? Members(MiniJson.Node node, string first, string second) =>
        node.Object is { Count: 2 } members && members.TryGetValue(first, out var a) && members.TryGetValue(second, out var b) ? [a, b] : null;
}
