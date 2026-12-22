using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ReadyM.Abi.LuaContracts;

/// <summary>
/// Lua's front end: reads the shapes, structs and enums a Lua file declares, without running it:
/// <code>
/// local Vector3 = readym.struct("TestMod3.Vector3", { x = "f32", y = "f32", z = "f32" })
/// local Team = readym.enum("TestMod3.Team", { red = 1, blue = 2 })
/// local Flag = readym.shape("TestMod3.Flag", {
///     team = "TestMod3.Team",
///     label = "string",
///     position = "TestMod3.Vector3",
/// })
/// </code>
/// Each table has to be a literal, so that the host knows the declaration before any mod runs and a C# mod can be
/// compiled against it. Fields keep the order they are written in. A field's kind with a dot in it names a struct or an
/// enum, which may be declared anywhere: later in the file, or by another mod.
/// </summary>
#if RM_GENERATOR
internal
#else
public
#endif
static class LuaSchemaParser
{
    private static readonly Regex Call = new(@"\breadym\s*\.\s*(shape|struct|enum)\s*\(\s*([""'])([^""'\n]*)\2\s*,\s*");

    public static SchemaSet Parse(string text, out IReadOnlyList<LuaContractError> errors)
    {
        var shapes = new List<ShapeSchema>();
        var structs = new List<StructSchema>();
        var enums = new List<EnumSchema>();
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
            else if (SchemaNames.Fields(label, name, pairs, problems) is { } fields)
            {
                if (what == "shape")
                    shapes.Add(new ShapeSchema(name, fields, line));
                else
                    structs.Add(new StructSchema(name, fields, line));
            }
        }

        return new SchemaSet(shapes, structs, enums);
    }

    // Whether the position sits after a -- on its own line
    private static bool InComment(string text, int index)
    {
        var start = text.LastIndexOf('\n', Math.Max(0, index - 1)) + 1;
        return text.IndexOf("--", start, index - start, StringComparison.Ordinal) >= 0;
    }
}
