using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ReadyM.Abi.LuaContracts;

/// <summary>
/// Reads the shapes a Lua file declares, without running it:
/// <code>
/// local Flag = readym.shape("TestMod3.Flag", {
///     team = "i32",
///     captured = "bool",
///     label = "string",
/// })
/// </code>
/// The table has to be a literal of name = "kind" pairs, so that the host knows the shape before any mod runs and a C#
/// mod can be compiled against it. Fields keep the order they are written in.
/// </summary>
#if RM_GENERATOR
internal
#else
public
#endif
static class LuaShapeParser
{
    private static readonly Regex Call = new(@"\breadym\s*\.\s*shape\s*\(\s*([""'])([^""'\n]*)\1\s*,\s*");
    private static readonly Regex Identifier = new(@"^[A-Za-z_]\w*$");
    private static readonly Regex Snake = new(@"^[a-z][a-z0-9_]*$");

    public static IReadOnlyList<ShapeSchema> Parse(string text, out IReadOnlyList<LuaContractError> errors)
    {
        var found = new List<ShapeSchema>();
        var problems = new List<LuaContractError>();
        errors = problems;

        foreach (Match call in Call.Matches(text))
        {
            if (InComment(text, call.Index))
                continue;

            var line = 1 + text.Take(call.Index).Count(c => c == '\n');
            var name = call.Groups[2].Value;
            var segments = name.Split('.');
            if (segments.Length < 2 || segments.Any(s => !Identifier.IsMatch(s)))
            {
                problems.Add(new LuaContractError(line, $"Shape {name} needs a dotted name, such as <Mod>.{name}, so shapes of different mods never clash"));
                continue;
            }

            if (found.Any(s => s.Name == name))
            {
                problems.Add(new LuaContractError(line, $"Shape {name} is declared twice"));
                continue;
            }

            var position = call.Index + call.Length;
            var at = line + text.Substring(call.Index, call.Length).Count(c => c == '\n');
            if (position >= text.Length || text[position] != '{')
            {
                problems.Add(new LuaContractError(at, $"Shape {name}: its fields must be a table written out here, name = \"kind\" pairs, so the server can read the shape before the mod runs"));
                continue;
            }

            if (!LuaTableReader.TryRead(text, ref position, ref at, out var pairs, out var error))
            {
                problems.Add(new LuaContractError(at, $"Shape {name}: {error}"));
                continue;
            }

            var fields = new List<ShapeField>();
            var ok = true;
            foreach (var (key, value, fieldLine) in pairs)
            {
                if (!Snake.IsMatch(key))
                {
                    problems.Add(new LuaContractError(fieldLine, $"Shape {name}: field {key} must be snake_case"));
                    ok = false;
                }
                else if (fields.Any(f => f.Name == key))
                {
                    problems.Add(new LuaContractError(fieldLine, $"Shape {name}: field {key} is declared twice"));
                    ok = false;
                }
                else if (!ShapeLayout.TryKind(value, out var kind))
                {
                    problems.Add(new LuaContractError(fieldLine, $"Shape {name}: field {key} is \"{value}\", which is no kind a shape can hold: use {ShapeLayout.KindNames}"));
                    ok = false;
                }
                else
                {
                    fields.Add(new ShapeField(key, kind));
                }
            }

            if (ok)
                found.Add(new ShapeSchema(name, fields, line));
        }

        return found;
    }

    // Whether the position sits after a -- on its own line
    private static bool InComment(string text, int index)
    {
        var start = text.LastIndexOf('\n', Math.Max(0, index - 1)) + 1;
        return text.IndexOf("--", start, index - start, StringComparison.Ordinal) >= 0;
    }
}
