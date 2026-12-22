using System.Collections.Generic;

namespace ReadyM.Abi.LuaContracts;

/// <summary>
/// Reads one Lua table constructor of <c>name = "text"</c> or <c>name = 12</c> pairs from source, without running it,
/// keeping the order the pairs are written in: the order a layout follows, which a running Lua table does not keep. A
/// bare text in quotes, with no name before it, comes back with an empty key.
/// </summary>
internal static class LuaTableReader
{
    /// <summary>
    /// From the opening brace at <paramref name="position"/> to past its closing one. Every value is text in quotes, or,
    /// when <paramref name="numbers"/>, a whole number. False, with what was found instead, for anything else: such a
    /// table is not a literal a reader can take.
    /// </summary>
    public static bool TryRead(string text, ref int position, ref int line, bool numbers, out List<(string Key, string Value, int Line)> pairs, out string? error)
    {
        pairs = [];
        error = null;
        position++;   // the opening brace

        while (true)
        {
            Skip(text, ref position, ref line);
            if (position >= text.Length)
                return Fail(out error, "the table is not closed");
            if (text[position] == '}')
            {
                position++;
                return true;
            }

            var keyLine = line;
            var start = position;
            if (!numbers && (text[position] == '"' || text[position] == '\''))
            {
                var bare = text[position++];
                start = position;
                while (position < text.Length && text[position] != bare && text[position] != '\n')
                    position++;

                if (position >= text.Length || text[position] != bare)
                    return Fail(out error, "a text is not closed");

                pairs.Add(("", text.Substring(start, position - start), keyLine));
                position++;
                Skip(text, ref position, ref line);
                if (position < text.Length && (text[position] == ',' || text[position] == ';'))
                    position++;
                continue;
            }

            while (position < text.Length && (char.IsLetterOrDigit(text[position]) || text[position] == '_'))
                position++;
            if (position == start || char.IsDigit(text[start]))
                return Fail(out error, $"expected a field name, found '{Near(text, start)}'");
            var key = text.Substring(start, position - start);

            Skip(text, ref position, ref line);
            if (position >= text.Length || text[position] != '=')
                return Fail(out error, $"expected '=' after {key}");
            position++;
            Skip(text, ref position, ref line);

            if (numbers)
            {
                start = position;
                if (position < text.Length && text[position] == '-')
                    position++;
                while (position < text.Length && char.IsDigit(text[position]))
                    position++;

                var ended = position >= text.Length || char.IsWhiteSpace(text[position]) || text[position] is ',' or ';' or '}' or '-';
                if (position == start || !char.IsDigit(text[position - 1]) || !ended)
                    return Fail(out error, $"{key} must be a whole number written out, found '{Near(text, start)}'");

                pairs.Add((key, text.Substring(start, position - start), keyLine));
            }
            else
            {
                if (position >= text.Length || (text[position] != '"' && text[position] != '\''))
                    return Fail(out error, $"{key} must be a kind in quotes, such as \"i32\", found '{Near(text, position)}'");

                var quote = text[position++];
                start = position;
                while (position < text.Length && text[position] != quote && text[position] != '\n')
                    position++;

                if (position >= text.Length || text[position] != quote)
                    return Fail(out error, $"the text of {key} is not closed");

                pairs.Add((key, text.Substring(start, position - start), keyLine));
                position++;
            }

            Skip(text, ref position, ref line);
            if (position < text.Length && (text[position] == ',' || text[position] == ';'))
                position++;
        }
    }

    /// <summary>Past spaces, line breaks and comments.</summary>
    public static void Skip(string text, ref int position, ref int line)
    {
        while (position < text.Length)
        {
            var c = text[position];
            if (c == '\n')
            {
                line++;
                position++;
            }
            else if (char.IsWhiteSpace(c))
            {
                position++;
            }
            else if (c == '-' && position + 1 < text.Length && text[position + 1] == '-')
            {
                while (position < text.Length && text[position] != '\n')
                    position++;
            }
            else
            {
                return;
            }
        }
    }

    private static string Near(string text, int position)
    {
        if (position >= text.Length)
            return "the end of the file";
        var end = position;
        while (end < text.Length && end - position < 20 && text[end] != '\n' && text[end] != ',')
            end++;
        return text.Substring(position, end - position).Trim();
    }

    private static bool Fail(out string? error, string message)
    {
        error = message;
        return false;
    }
}
