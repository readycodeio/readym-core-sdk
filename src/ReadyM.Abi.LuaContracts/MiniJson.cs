using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ReadyM.Abi.LuaContracts;

/// <summary>
/// A JSON reader of the size a schema file needs: this assembly is compiled into a source generator, which carries no
/// JSON library. Objects are dictionaries, arrays are lists, numbers are doubles, the rest are themselves.
/// </summary>
internal sealed class MiniJson
{
    private readonly string _text;
    private int _position;

    private MiniJson(string text) => _text = text;

    /// <summary>The 1-based line of a value this reader returned, for an error that points at it.</summary>
    public sealed class Node(object? value, int line)
    {
        public object? Value { get; } = value;
        public int Line { get; } = line;

        public Dictionary<string, Node>? Object => Value as Dictionary<string, Node>;
        public List<Node>? Array => Value as List<Node>;
        public string? Text => Value as string;
    }

    /// <summary>The document, or null with what is wrong and on which line.</summary>
    public static Node? Parse(string text, out string? error, out int line)
    {
        var reader = new MiniJson(text);
        try
        {
            var value = reader.Value();
            reader.Space();
            if (reader._position < text.Length)
                throw new FormatException("something follows the document's end");

            error = null;
            line = 0;
            return value;
        }
        catch (FormatException e)
        {
            error = e.Message;
            line = reader.Line(Math.Min(reader._position, text.Length));
            return null;
        }
    }

    private int Line(int position)
    {
        var line = 1;
        for (var i = 0; i < position; i++)
        {
            if (_text[i] == '\n')
                line++;
        }

        return line;
    }

    private void Space()
    {
        while (_position < _text.Length && char.IsWhiteSpace(_text[_position]))
            _position++;
    }

    private char Peek()
    {
        Space();
        return _position < _text.Length ? _text[_position] : throw new FormatException("the document ends early");
    }

    private Node Value()
    {
        var c = Peek();
        var line = Line(_position);
        switch (c)
        {
            case '{':
            {
                _position++;
                var members = new Dictionary<string, Node>(StringComparer.Ordinal);
                while (Peek() != '}')
                {
                    if (members.Count > 0)
                        Expect(',');

                    if (Peek() != '"')
                        throw new FormatException("expected a member name in quotes");

                    var name = String();
                    Expect(':');
                    if (members.ContainsKey(name))
                        throw new FormatException($"\"{name}\" is given twice");

                    members.Add(name, Value());
                }

                _position++;
                return new Node(members, line);
            }
            case '[':
            {
                _position++;
                var items = new List<Node>();
                while (Peek() != ']')
                {
                    if (items.Count > 0)
                        Expect(',');

                    items.Add(Value());
                }

                _position++;
                return new Node(items, line);
            }
            case '"':
                return new Node(String(), line);
            default:
            {
                var start = _position;
                while (_position < _text.Length && (char.IsLetterOrDigit(_text[_position]) || _text[_position] is '-' or '+' or '.'))
                    _position++;

                var word = _text.Substring(start, _position - start);
                return word switch
                {
                    "true" => new Node(true, line),
                    "false" => new Node(false, line),
                    "null" => new Node(null, line),
                    _ when double.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) => new Node(number, line),
                    _ => throw new FormatException($"'{(word.Length > 0 ? word : c.ToString())}' is no JSON value"),
                };
            }
        }
    }

    private void Expect(char c)
    {
        if (Peek() != c)
            throw new FormatException($"expected '{c}'");

        _position++;
    }

    private string String()
    {
        _position++;   // the opening quote
        var sb = new StringBuilder();
        while (true)
        {
            if (_position >= _text.Length || _text[_position] == '\n')
                throw new FormatException("a text is not closed");

            var c = _text[_position++];
            if (c == '"')
                return sb.ToString();

            if (c != '\\')
            {
                sb.Append(c);
                continue;
            }

            if (_position >= _text.Length)
                throw new FormatException("a text is not closed");

            var escape = _text[_position++];
            switch (escape)
            {
                case 'n': sb.Append('\n'); break;
                case 't': sb.Append('\t'); break;
                case 'r': sb.Append('\r'); break;
                case 'b': sb.Append('\b'); break;
                case 'f': sb.Append('\f'); break;
                case 'u':
                    if (_position + 4 > _text.Length || !int.TryParse(_text.Substring(_position, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code))
                        throw new FormatException("a \\u escape needs four hex digits");

                    sb.Append((char)code);
                    _position += 4;
                    break;
                case '"' or '\\' or '/': sb.Append(escape); break;
                default: throw new FormatException($"'\\{escape}' is no escape");
            }
        }
    }
}
