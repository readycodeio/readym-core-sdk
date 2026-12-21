using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ReadyM.Abi.LuaContracts;

/// <summary>
/// The same description as a file any tool can write and read, which a mod may ship as <c>server/shapes.json</c>
/// instead of declaring in its language:
/// <code>{ "shapes": [ { "name": "TestMod3.Flag", "fields": [ { "name": "team", "kind": "i32" } ] } ] }</code>
/// Read and written by hand: this assembly is compiled into a source generator, which carries no JSON library.
/// </summary>
#if RM_GENERATOR
internal
#else
public
#endif
static class ShapeSchemaJson
{
    private static readonly Regex Shape = new(@"\{\s*""name""\s*:\s*""([^""]*)""\s*,\s*""fields""\s*:\s*\[(.*?)\]\s*\}", RegexOptions.Singleline);
    private static readonly Regex Field = new(@"\{\s*""name""\s*:\s*""([^""]*)""\s*,\s*""kind""\s*:\s*""([^""]*)""\s*\}");
    private static readonly Regex Envelope = new(@"^\s*\{\s*""shapes""\s*:\s*\[(.*)\]\s*\}\s*$", RegexOptions.Singleline);

    public static string Write(IEnumerable<ShapeSchema> shapes)
    {
        var sb = new StringBuilder("{\n  \"shapes\": [");
        var first = true;
        foreach (var shape in shapes)
        {
            sb.Append(first ? "\n" : ",\n");
            first = false;
            sb.Append("    { \"name\": \"").Append(shape.Name).Append("\", \"fields\": [");
            sb.Append(string.Join(", ", shape.Fields.Select(f => $"{{ \"name\": \"{f.Name}\", \"kind\": \"{ShapeLayout.NameOf(f.Kind)}\" }}")));
            sb.Append("] }");
        }

        return sb.Append(first ? "]\n}" : "\n  ]\n}").ToString();
    }

    /// <summary>
    /// Exactly what <see cref="Write"/> produces, in any spacing: each shape its name then its fields, each field its
    /// name then its kind. Anything else is an error, never a guess.
    /// </summary>
    public static IReadOnlyList<ShapeSchema> Read(string json, out IReadOnlyList<LuaContractError> errors)
    {
        var found = new List<ShapeSchema>();
        var problems = new List<LuaContractError>();
        errors = problems;

        var envelope = Envelope.Match(json);
        if (!envelope.Success)
        {
            problems.Add(new LuaContractError(1, "A shapes file is { \"shapes\": [ { \"name\": ..., \"fields\": [ { \"name\": ..., \"kind\": ... } ] } ] }"));
            return found;
        }

        var body = envelope.Groups[1].Value;
        var consumed = 0;
        foreach (Match shape in Shape.Matches(body))
        {
            consumed += shape.Length;
            var name = shape.Groups[1].Value;
            var line = 1 + json.Take(envelope.Groups[1].Index + shape.Index).Count(c => c == '\n');
            var fields = new List<ShapeField>();
            var ok = true;
            var fieldText = shape.Groups[2].Value;
            var fieldChars = 0;
            foreach (Match field in Field.Matches(fieldText))
            {
                fieldChars += field.Length;
                if (ShapeLayout.TryKind(field.Groups[2].Value, out var kind))
                {
                    fields.Add(new ShapeField(field.Groups[1].Value, kind));
                }
                else
                {
                    problems.Add(new LuaContractError(line, $"Shape {name}: field {field.Groups[1].Value} is \"{field.Groups[2].Value}\", which is no kind a shape can hold: use {ShapeLayout.KindNames}"));
                    ok = false;
                }
            }

            if (Meaningful(fieldText) != fieldChars - Spaces(Field.Matches(fieldText)))
            {
                problems.Add(new LuaContractError(line, $"Shape {name}: a field is not {{ \"name\": ..., \"kind\": ... }}"));
                ok = false;
            }

            if (ok)
                found.Add(new ShapeSchema(name, fields, line));
        }

        if (Meaningful(body) != consumed - Spaces(Shape.Matches(body)) && problems.Count == 0)
            problems.Add(new LuaContractError(1, "A shape in the shapes file is not { \"name\": ..., \"fields\": [ ... ] }"));

        return found;
    }

    // Characters that are neither spacing nor the commas between entries
    private static int Meaningful(string text) => text.Count(c => !char.IsWhiteSpace(c) && c != ',');

    private static int Spaces(MatchCollection matches) => matches.Cast<Match>().Sum(m => m.Value.Count(c => char.IsWhiteSpace(c) || c == ','));
}
