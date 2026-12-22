using System;
using System.Security.Cryptography;
using System.Text;

namespace ReadyM.Api.Saves.Database;

/// <summary>
/// The one rule for real names in the database, the same on every database: snake case, and past
/// <see cref="MaxLength"/> characters a prefix of the name with a hash of all of it. The save generator compiles this
/// file too, so names are fixed at build time.
/// </summary>
internal static class DatabaseNameHelper
{
    /// <summary>The key column of every component table: the entity's row id.</summary>
    public const string EntityIdColumn = "entity_id";

    /// <summary>The longest name every database takes as it is (Postgres's limit).</summary>
    public const int MaxLength = 63;

    private const int HashLength = 8;

    /// <summary>The table of the component saved as <paramref name="saveName"/>.</summary>
    public static string ComponentTable(string saveName) => Shorten("c_" + Snake(saveName), MaxLength);

    /// <summary>The column of the field saved under <paramref name="saveKey"/>.</summary>
    public static string Column(string saveKey) => Shorten(Snake(saveKey), MaxLength);

    /// <summary><paramref name="name"/>, or past <paramref name="maxLength"/> its start, "_" and 8 hex digits of its SHA-256.</summary>
    public static string Shorten(string name, int maxLength)
    {
        if (maxLength <= HashLength + 1)
            throw new ArgumentOutOfRangeException(nameof(maxLength), maxLength,
                $"A name shortened to {maxLength} characters has no room for its {HashLength + 1}-character hash.");
        if (name.Length <= maxLength)
            return name;

        byte[] hash;
        using (var sha = SHA256.Create())
            hash = sha.ComputeHash(Encoding.UTF8.GetBytes(name));

        var shortened = new StringBuilder(name, 0, maxLength - HashLength - 1, maxLength).Append('_');
        for (var i = 0; i < HashLength / 2; i++)
            shortened.Append(hash[i].ToString("x2"));
        return shortened.ToString();
    }

    // "LevelOffset" is "level_offset", "HTTPServer" "http_server", "readym.health" "readym_health": a word starts at an
    // upper-case letter after a lower-case letter or a digit, or before a lower-case one; any other character separates.
    private static string Snake(string name)
    {
        var snake = new StringBuilder(name.Length + 8);
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (IsUpper(c))
            {
                var previous = i > 0 ? name[i - 1] : '\0';
                var next = i + 1 < name.Length ? name[i + 1] : '\0';
                if (IsLower(previous) || IsDigit(previous) || (IsUpper(previous) && IsLower(next)))
                    Separate(snake);
                snake.Append((char)(c + ('a' - 'A')));
            }
            else if (IsLower(c) || IsDigit(c))
            {
                snake.Append(c);
            }
            else
            {
                Separate(snake);
            }
        }

        if (snake.Length > 0 && snake[snake.Length - 1] == '_')
            snake.Length--;
        if (snake.Length == 0)
            throw new ArgumentException($"Name '{name}' has no letter or digit in [A-Za-z0-9] to build a database name from.");
        return snake.ToString();
    }

    private static void Separate(StringBuilder snake)
    {
        if (snake.Length > 0 && snake[snake.Length - 1] != '_')
            snake.Append('_');
    }

    private static bool IsUpper(char c) => c is >= 'A' and <= 'Z';

    private static bool IsLower(char c) => c is >= 'a' and <= 'z';

    private static bool IsDigit(char c) => c is >= '0' and <= '9';
}
