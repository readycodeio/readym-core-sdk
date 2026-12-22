using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace ReadyM.Abi.LuaContracts;

/// <summary>The rules every front end holds a declaration to, whatever form it was written in.</summary>
internal static class SchemaNames
{
    private static readonly Regex Identifier = new(@"^[A-Za-z_]\w*$");
    private static readonly Regex Snake = new(@"^[a-z][a-z0-9_]*$");

    /// <summary>Null for a dotted name of identifiers; else why it is none.</summary>
    public static string? DottedProblem(string label, string name)
    {
        var segments = name.Split('.');
        return segments.Length < 2 || segments.Any(s => !Identifier.IsMatch(s))
            ? $"{label} {name} needs a dotted name, such as <Mod>.{name}, so declarations of different mods never clash"
            : null;
    }

    /// <summary>The fields of name and kind pairs; null, with the problems added, when any is wrong.</summary>
    public static List<ShapeField>? Fields(string label, string name, IEnumerable<(string Key, string Value, int Line)> pairs, List<LuaContractError> problems)
    {
        var fields = new List<ShapeField>();
        var ok = true;
        foreach (var (key, value, line) in pairs)
        {
            if (!Snake.IsMatch(key))
                problems.Add(new LuaContractError(line, $"{label} {name}: field {key} must be snake_case"));
            else if (fields.Any(f => f.Name == key))
                problems.Add(new LuaContractError(line, $"{label} {name}: field {key} is declared twice"));
            else if (ShapeLayout.TryKind(value, out var kind))
            {
                fields.Add(new ShapeField(key, kind));
                continue;
            }
            else if (value.Contains(".") && DottedProblem("", value) is null)
            {
                fields.Add(new ShapeField(key, ShapeKind.Named, value));
                continue;
            }
            else
                problems.Add(new LuaContractError(line, $"{label} {name}: field {key} is \"{value}\", which is nothing a field can hold: use {ShapeLayout.KindNames}"));

            ok = false;
        }

        return ok ? fields : null;
    }

    /// <summary>The values of name and number pairs; null, with the problems added, when any is wrong.</summary>
    public static List<EnumValue>? Values(string label, string name, IEnumerable<(string Key, string Value, int Line)> pairs, List<LuaContractError> problems)
    {
        var values = new List<EnumValue>();
        var ok = true;
        foreach (var (key, value, line) in pairs)
        {
            if (!Snake.IsMatch(key))
                problems.Add(new LuaContractError(line, $"{label} {name}: value {key} must be snake_case"));
            else if (values.Any(v => v.Name == key))
                problems.Add(new LuaContractError(line, $"{label} {name}: value {key} is declared twice"));
            else if (!int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number))
                problems.Add(new LuaContractError(line, $"{label} {name}: value {key} is {value}, which is no whole number of 32 bits"));
            else
            {
                values.Add(new EnumValue(key, number));
                continue;
            }

            ok = false;
        }

        if (ok && values.Count == 0)
        {
            problems.Add(new LuaContractError(1, $"{label} {name} has no values"));
            ok = false;
        }

        return ok ? values : null;
    }
}
