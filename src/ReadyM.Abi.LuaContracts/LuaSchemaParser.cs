using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ReadyM.Abi.LuaContracts;

/// <summary>
/// Lua's front end: reads the shapes, mixins, structs and enums a Lua file declares, without running it:
/// <code>
/// local Vector3 = readym.struct("TestMod3.Vector3", { x = "f32", y = "f32", z = "f32" })
/// local Team = readym.enum("TestMod3.Team", { red = 1, blue = 2 })
/// local Guarded = readym.mixin("TestMod3.Guarded", { guards = "i32" })
/// local Flag = readym.shape("TestMod3.Flag", {
///     "TestMod3.Guarded",
///     team = "TestMod3.Team",
///     label = "string",
///     position = "TestMod3.Vector3",
/// })
/// </code>
/// Each table has to be a literal, so that the host knows the declaration before any mod runs and a C# mod can be
/// compiled against it. Fields keep the order they are written in. A field's kind with a dot in it names a struct or an
/// enum, which may be declared anywhere: later in the file, or by another mod. In a shape's table a name with no field
/// name before it is a mixin the shape includes. A shape or mixin may state options in a third table, also a literal:
/// <c>{ index = { "number", "label" }, base = "Other.Shape" }</c>. <c>readym.extend("Other.Shape", "My.Mixin")</c> adds
/// a mixin to a shape, another mod's included, and a third text is the prefix its fields show under on that shape.
/// </summary>
#if RM_GENERATOR
internal
#else
public
#endif
static class LuaSchemaParser
{
    private static readonly Regex Call = new(@"\breadym\s*\.\s*(shape|mixin|struct|enum)\s*\(\s*([""'])([^""'\n]*)\2\s*,\s*");

    private static readonly Regex Extend = new(@"\breadym\s*\.\s*extend\s*\(\s*([""'])([^""'\n]*)\1\s*,\s*([""'])([^""'\n]*)\3\s*(?:,\s*([""'])([^""'\n]*)\5\s*)?\)");
    private static readonly Regex IndexOption = new(@"\bindex\s*=\s*(?:\{([^{}]*)\}|([""'][^""'\n]*[""']))");
    private static readonly Regex BaseOption = new(@"\bbase\s*=\s*([""'])([^""'\n]*)\1");
    private static readonly Regex Quoted = new(@"([""'])([^""'\n]*)\1");
    private static readonly Regex OptionKey = new(@"(?:^|[{,;\s])([A-Za-z_]\w*)\s*=");

    // The options table after a declaration's fields, when there is one: what is indexed, and what a shape is built on
    private static bool Options(string text, ref int position, ref int line, string label, string name, bool shape, List<ShapeField> fields, out string? built, List<LuaContractError> problems)
    {
        built = null;
        var at = position;
        var atLine = line;
        LuaTableReader.Skip(text, ref at, ref atLine);
        if (at >= text.Length || text[at] != ',')
            return true;

        at++;
        LuaTableReader.Skip(text, ref at, ref atLine);
        if (at >= text.Length || text[at] != '{')
        {
            problems.Add(new LuaContractError(atLine, $"{label} {name}: its options must be a table written out here, such as {{ index = {{ \"number\" }} }}"));
            return false;
        }

        var depth = 0;
        var end = at;
        for (; end < text.Length; end++)
        {
            if (text[end] == '{') depth++;
            else if (text[end] == '}' && --depth == 0) break;
        }

        if (end >= text.Length)
        {
            problems.Add(new LuaContractError(atLine, $"{label} {name}: its options table is not closed"));
            return false;
        }

        var options = text.Substring(at + 1, end - at - 1);
        // Keys inside the index's own list are not options
        var top = IndexOption.Replace(options, "index = 0");
        foreach (Match key in OptionKey.Matches(top))
        {
            if (key.Groups[1].Value is "index" || shape && key.Groups[1].Value is "base")
                continue;

            problems.Add(new LuaContractError(atLine, $"{label} {name}: {key.Groups[1].Value} is no option{(shape ? ": a shape's are index and base" : ": a mixin's is index")}"));
            return false;
        }

        var ok = true;
        if (IndexOption.Match(options) is { Success: true } index)
        {
            foreach (Match indexed in Quoted.Matches(index.Groups[1].Success ? index.Groups[1].Value : index.Groups[2].Value))
            {
                var which = fields.FindIndex(f => f.Name == indexed.Groups[2].Value);
                if (which < 0)
                {
                    problems.Add(new LuaContractError(atLine, $"{label} {name}: index names {indexed.Groups[2].Value}, which is no field of its own"));
                    ok = false;
                }
                else
                    fields[which] = fields[which] with { Indexed = true };
            }
        }

        if (shape && BaseOption.Match(options) is { Success: true } based)
        {
            built = based.Groups[2].Value;
            if (SchemaNames.DottedProblem("", built) is not null)
            {
                problems.Add(new LuaContractError(atLine, $"{label} {name}: base \"{built}\" is no shape's dotted name"));
                ok = false;
            }
        }

        line = atLine + options.Count(c => c == '\n');
        position = end + 1;
        return ok;
    }

    public static SchemaSet Parse(string text, out IReadOnlyList<LuaContractError> errors)
    {
        var shapes = new List<ShapeSchema>();
        var structs = new List<StructSchema>();
        var enums = new List<EnumSchema>();
        var mixins = new List<MixinSchema>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        var problems = new List<LuaContractError>();
        errors = problems;

        foreach (Match call in Call.Matches(text))
        {
            if (InComment(text, call.Index))
                continue;

            var line = 1 + text.Take(call.Index).Count(c => c == '\n');
            var what = call.Groups[1].Value;
            var label = char.ToUpperInvariant(what[0]) + what.Substring(1);
            var name = call.Groups[3].Value;

            if (SchemaNames.DottedProblem(label, name) is { } nameProblem)
            {
                problems.Add(new LuaContractError(line, nameProblem));
                continue;
            }

            if (!names.Add(name))
            {
                problems.Add(new LuaContractError(line, $"{label} {name} is declared twice"));
                continue;
            }

            var position = call.Index + call.Length;
            var at = line + text.Substring(call.Index, call.Length).Count(c => c == '\n');
            var isEnum = what == "enum";
            if (position >= text.Length || text[position] != '{')
            {
                problems.Add(new LuaContractError(at, isEnum
                    ? $"{label} {name}: its values must be a table written out here, name = number pairs, so the server can read the enum before the mod runs"
                    : $"{label} {name}: its fields must be a table written out here, name = \"kind\" pairs, so the server can read it before the mod runs"));
                continue;
            }

            if (!LuaTableReader.TryRead(text, ref position, ref at, isEnum, out var pairs, out var error))
            {
                problems.Add(new LuaContractError(at, $"{label} {name}: {error}"));
                continue;
            }

            if (isEnum)
            {
                if (SchemaNames.Values(label, name, pairs, problems) is { } values)
                    enums.Add(new EnumSchema(name, values, line));
            }
            else if (what == "shape")
            {
                var includes = new List<IncludeSchema>();
                if (SchemaNames.Fields(label, name, pairs, problems, includes) is { } fields && Options(text, ref position, ref at, label, name, true, fields, out var built, problems))
                    shapes.Add(new ShapeSchema(name, fields, line) { Includes = includes, Base = built });
            }
            else if (SchemaNames.Fields(label, name, pairs, problems) is { } fields)
            {
                if (what == "mixin")
                {
                    if (Options(text, ref position, ref at, label, name, false, fields, out _, problems))
                        mixins.Add(new MixinSchema(name, fields, line));
                }
                else
                    structs.Add(new StructSchema(name, fields, line));
            }
        }

        var extends = new List<ExtendSchema>();
        foreach (Match extend in Extend.Matches(text))
        {
            if (InComment(text, extend.Index))
                continue;

            var line = 1 + text.Take(extend.Index).Count(c => c == '\n');
            if (SchemaNames.DottedProblem("", extend.Groups[2].Value) is not null || SchemaNames.DottedProblem("", extend.Groups[4].Value) is not null)
                problems.Add(new LuaContractError(line, "readym.extend takes a shape's dotted name, then a mixin's, then a prefix if it gives one"));
            else if (SchemaNames.PrefixProblem(extend.Groups[6].Value) is { } prefixProblem)
                problems.Add(new LuaContractError(line, $"readym.extend: {prefixProblem}"));
            else
                extends.Add(new ExtendSchema(extend.Groups[2].Value, extend.Groups[4].Value, line, extend.Groups[6].Value));
        }

        return new SchemaSet(shapes, structs, enums) { Mixins = mixins, Extends = extends };
    }

    // Whether the position sits after a -- on its own line
    private static bool InComment(string text, int index)
    {
        var start = text.LastIndexOf('\n', Math.Max(0, index - 1)) + 1;
        return text.IndexOf("--", start, index - start, StringComparison.Ordinal) >= 0;
    }
}
