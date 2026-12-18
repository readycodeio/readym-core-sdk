using System.Collections.Generic;

namespace ReadyM.Abi.LuaContracts;

/// <summary>Lua's reserved words: a projected name that is one gets a trailing underscore, so mods can write it.</summary>
internal static class LuaKeywords
{
    private static readonly HashSet<string> Reserved =
    [
        "and", "break", "do", "else", "elseif", "end", "false", "for", "function", "goto", "if", "in",
        "local", "nil", "not", "or", "repeat", "return", "then", "true", "until", "while",
    ];

    public static string Escape(string name) => Reserved.Contains(name) ? name + "_" : name;
}
