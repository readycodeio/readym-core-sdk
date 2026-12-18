using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ReadyM.Abi.LuaContracts;

/// <summary>
/// Reads the contracts in a Lua file from its lua-language-server annotations:
/// <code>
/// ---@export
/// ---@class TestMod2.Counter
/// local counter = {}
///
/// ---Adds to the count and returns the new total.
/// ---@param amount i32
/// ---@return i32
/// function counter.add(amount) ... end
/// </code>
/// Every <c>function counter.name(...)</c> is part of the contract, except a name starting with an underscore. An
/// annotation block is the run of <c>---</c> lines right above a line.
/// </summary>
#if RM_GENERATOR
internal
#else
public
#endif
static class LuaContractParser
{
    private static readonly Regex Table = new(@"^(?:local\s+)?([A-Za-z_]\w*)\s*=\s*\{\s*\}\s*(?:--.*)?$");
    private static readonly Regex Function = new(@"^function\s+([A-Za-z_]\w*)\s*([.:])\s*([A-Za-z_]\w*)\s*\(([^)]*)\)");
    private static readonly Regex Identifier = new(@"^[A-Za-z_]\w*$");

    // Lua's own types, and ReadyM's aliases for the exact kinds (declared as ---@alias i32 integer and so on)
    private static readonly Dictionary<string, string> Kinds = new()
    {
        ["boolean"] = "bool", ["integer"] = "i64", ["number"] = "f64", ["string"] = "str",
        ["i32"] = "i32", ["u32"] = "u32", ["i64"] = "i64", ["f64"] = "f64",
    };

    private const string KindHelp = "use boolean, integer, number or string, or i32, u32, i64 or f64";

    public static LuaContractSet Parse(string text)
    {
        var errors = new List<LuaContractError>();
        var contracts = new List<Builder>();
        var byTable = new Dictionary<string, Builder>(StringComparer.Ordinal);
        var block = new List<(int Line, string Text)>();

        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd('\r').Trim();
            if (i == 0 && line.Length > 0 && line[0] == '﻿')
                line = line.Substring(1);

            if (line.StartsWith("---", StringComparison.Ordinal))
            {
                block.Add((i + 1, line.Substring(3)));
                continue;
            }

            var annotations = Annotations.Read(block);
            block.Clear();

            if (annotations.Export is { } exportLine)
            {
                if (annotations.Class is not { } declared)
                    errors.Add(new LuaContractError(exportLine, "---@export goes on a ---@class, in the same annotation block"));
                else if (StartContract(declared.Name, declared.Line, line, errors) is { } contract)
                {
                    if (contracts.Any(c => c.Name == contract.Name))
                        errors.Add(new LuaContractError(declared.Line, $"{contract.Name} is declared twice"));
                    else
                    {
                        contracts.Add(contract);
                        byTable[contract.Table] = contract;
                    }
                }

                continue;
            }

            var function = Function.Match(line);
            if (function.Success && byTable.TryGetValue(function.Groups[1].Value, out var owner))
                AddMethod(owner, function, i + 1, annotations, errors);
        }

        return new LuaContractSet(contracts.Where(c => !c.Failed).Select(c => c.Build()).ToList(), errors);
    }

    private static Builder? StartContract(string name, int line, string next, List<LuaContractError> errors)
    {
        var segments = name.Split('.');
        if (segments.Length < 2 || segments.Any(s => !Identifier.IsMatch(s)))
        {
            errors.Add(new LuaContractError(line, $"Contract {name} needs a dotted name, such as <Mod>.{name}, so contracts of different mods never clash"));
            return null;
        }

        var table = Table.Match(next);
        if (!table.Success)
        {
            errors.Add(new LuaContractError(line, $"Contract {name} must be followed by the table that implements it, such as local {Names.Snake(segments.Last())} = {{}}"));
            return null;
        }

        return new Builder(name, table.Groups[1].Value, line);
    }

    private static void AddMethod(Builder owner, Match function, int line, Annotations annotations, List<LuaContractError> errors)
    {
        var luaName = function.Groups[3].Value;
        if (luaName.StartsWith("_", StringComparison.Ordinal))
            return;   // a private helper on the table

        var where = $"{owner.Name}.{luaName}";
        void Fail(int at, string message)
        {
            errors.Add(new LuaContractError(at, $"{where}: {message}"));
            owner.Failed = true;
        }

        if (function.Groups[2].Value == ":")
        {
            Fail(line, $"declare it as {owner.Table}.{luaName}: an export is called without self");
            return;
        }

        var names = function.Groups[4].Value.Split(',').Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
        if (names.Contains("..."))
        {
            Fail(line, "takes ..., and an export takes a fixed list of parameters");
            return;
        }

        var parameters = new List<LuaContractParam>();
        foreach (var name in names)
        {
            if (!annotations.Params.TryGetValue(name, out var annotated))
            {
                Fail(line, $"parameter {name} has no ---@param {name} <type>");
                continue;
            }

            if (Kind(annotated.Type, annotated.Line, $"parameter {name}", Fail) is { } kind)
                parameters.Add(new LuaContractParam(Camel(name), kind));
        }

        foreach (var extra in annotations.Params.Where(p => !names.Contains(p.Key)))
            Fail(extra.Value.Line, $"---@param {extra.Key} names no parameter of the function");

        var ret = "void";
        if (annotations.Returns.Count > 1)
            Fail(annotations.Returns[1].Line, "returns one value at most");
        else if (annotations.Returns.Count == 1 && Kind(annotations.Returns[0].Type, annotations.Returns[0].Line, "the return", Fail) is { } returned)
            ret = returned;

        var csharp = Pascal(luaName);
        if (owner.Methods.Any(m => m.LuaName == luaName))
            Fail(line, "is declared twice");
        else if (owner.Methods.FirstOrDefault(m => m.Name == csharp) is { } clash)
            Fail(line, $"is {csharp} in C#, as {clash.LuaName} is: rename one");

        if (owner.Failed || parameters.Count != names.Count)
            return;

        var signature = $"{owner.Name}.{luaName}({string.Join(",", parameters.Select(p => p.Kind))})";
        owner.Methods.Add(new LuaContractMethod(luaName, csharp, FnId.Of(signature), parameters, ret, annotations.Doc, line));
    }

    private static string? Kind(string type, int line, string what, Action<int, string> fail)
    {
        if (type.StartsWith("fun", StringComparison.Ordinal))
        {
            fail(line, $"{what} is a function, which a Lua export cannot take or return yet");
            return null;
        }

        if (type.EndsWith("?", StringComparison.Ordinal) || type.IndexOf('|') >= 0)
        {
            fail(line, $"{what} is {type}: an export's values are never nil and have one type; {KindHelp}");
            return null;
        }

        if (Kinds.TryGetValue(type, out var kind))
            return kind;

        fail(line, $"{what} is {type}, which the host ABI cannot carry: {KindHelp}");
        return null;
    }

    /// <summary>greeted_count to GreetedCount; a trailing underscore, from an escaped Lua keyword, is dropped.</summary>
    private static string Pascal(string snake)
    {
        var sb = new StringBuilder(snake.Length);
        foreach (var part in snake.Split('_').Where(p => p.Length > 0))
            sb.Append(char.ToUpperInvariant(part[0])).Append(part.Substring(1));
        return sb.ToString();
    }

    private static string Camel(string snake)
    {
        var pascal = Pascal(snake);
        return pascal.Length == 0 ? snake : char.ToLowerInvariant(pascal[0]) + pascal.Substring(1);
    }

    private sealed class Builder(string name, string table, int line)
    {
        public string Name { get; } = name;
        public string Table { get; } = table;
        public List<LuaContractMethod> Methods { get; } = [];
        public bool Failed { get; set; }

        public LuaContract Build()
        {
            var last = Name.Substring(Name.LastIndexOf('.') + 1);
            return new LuaContract(Name, Name.Substring(0, Name.LastIndexOf('.')), "I" + last, Names.Module(last), Methods, line);
        }
    }

    /// <summary>What one annotation block says: @export, @class, @param, @return, and its doc lines.</summary>
    private sealed class Annotations
    {
        public int? Export { get; private set; }
        public (string Name, int Line)? Class { get; private set; }
        public Dictionary<string, (string Type, int Line)> Params { get; } = new(StringComparer.Ordinal);
        public List<(string Type, int Line)> Returns { get; } = [];
        public List<string> Doc { get; } = [];

        public static Annotations Read(List<(int Line, string Text)> block)
        {
            var result = new Annotations();
            foreach (var (line, raw) in block)
            {
                var text = raw.Trim();
                if (!text.StartsWith("@", StringComparison.Ordinal))
                {
                    if (text.Length > 0 && !text.StartsWith("-", StringComparison.Ordinal))
                        result.Doc.Add(text);
                    continue;
                }

                var words = text.Substring(1).Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
                switch (words[0])
                {
                    case "export":
                        result.Export = line;
                        break;
                    case "class" when words.Length > 1:
                        // ---@class (exact) Name : Base
                        var name = words.Skip(1).FirstOrDefault(w => !w.StartsWith("(", StringComparison.Ordinal));
                        if (name is not null)
                            result.Class = (name.TrimEnd(':'), line);
                        break;
                    case "param" when words.Length > 2:
                        result.Params[words[1].TrimEnd('?')] = (words[1].EndsWith("?", StringComparison.Ordinal) ? words[2] + "?" : TypeOf(words, 2), line);
                        break;
                    case "return" when words.Length > 1:
                        result.Returns.Add((TypeOf(words, 1), line));
                        break;
                }
            }

            return result;
        }

        // fun(a: integer, b: string): boolean spans words; any other type is one word
        private static string TypeOf(string[] words, int start)
        {
            if (!words[start].StartsWith("fun", StringComparison.Ordinal))
                return words[start];
            return string.Join(" ", words.Skip(start));
        }
    }
}
