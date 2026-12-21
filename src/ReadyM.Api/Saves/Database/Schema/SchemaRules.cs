using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace ReadyM.Api.Saves.Database.Schema;

/// <summary>
/// The checks a model and a snapshot pass before any comparison; the first broken rule throws
/// <see cref="ArgumentException"/>.
/// </summary>
internal static class SchemaRules
{
    public static void Check(SchemaModel model)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var table in model.Tables)
        {
            Check(table);
            if (!names.Add(table.Name))
                throw new ArgumentException($"Table '{table.Name}' is declared twice.");
        }
    }

    public static void Check(SchemaSnapshot snapshot)
    {
        Check(new SchemaModel(snapshot.Tables.Select(t => t.Table).ToArray()));

        var owners = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var table in snapshot.Tables)
        {
            CheckRealName(table.Table.Name, table.RealName);
            CheckRealNameIsFree(owners, table.Table.Name, table.RealName);
        }
    }

    public static void CheckRealName(string saveName, string realName)
        => TableDescriptor.CheckName(realName, $"Table '{saveName}', real");

    /// <summary>Records <paramref name="realName"/> as <paramref name="saveName"/>'s; throws if another table has it.</summary>
    public static void CheckRealNameIsFree(Dictionary<string, string> owners, string saveName, string realName)
    {
        if (owners.TryGetValue(realName, out var owner) && owner != saveName)
            throw new ArgumentException($"Tables '{owner}' and '{saveName}' have the same real name '{realName}'.");
        owners[realName] = saveName;
    }

    private static void Check(TableModel table)
    {
        if (table.Name.Length == 0)
            throw new ArgumentException("A table has an empty save name.");

        var columns = new Dictionary<string, ColumnModel>(StringComparer.Ordinal);
        foreach (var column in table.Columns)
        {
            TableDescriptor.CheckName(column.Name, $"Table '{table.Name}', column");
            if (!columns.ContainsKey(column.Name))
                columns.Add(column.Name, column);
            else
                throw new ArgumentException($"Table '{table.Name}', column '{column.Name}' is declared twice.");
            if (!Enum.IsDefined(typeof(SaveColumnType), column.Type))
                throw new ArgumentException($"Table '{table.Name}', column '{column.Name}' has an undefined type {(int)column.Type}.");
            if (column.Default is { } text)
                CheckDefault(table.Name, column.Name, column.Type, text);
        }

        if (table.Key.Count == 0)
            throw new ArgumentException($"Table '{table.Name}' has no key column.");
        var key = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in table.Key)
        {
            if (!columns.TryGetValue(name, out var column))
                throw new ArgumentException($"Table '{table.Name}' has key column '{name}', which is not one of its columns.");
            if (!key.Add(name))
                throw new ArgumentException($"Table '{table.Name}' names key column '{name}' twice.");
            if (column.Nullable)
                throw new ArgumentException($"Table '{table.Name}', key column '{name}' is nullable.");
        }

        var indexes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var index in table.Indexes)
        {
            if (index.Columns.Count == 0)
                throw new ArgumentException($"Table '{table.Name}' has an index with no column.");
            var indexed = new HashSet<string>(StringComparer.Ordinal);
            foreach (var name in index.Columns)
            {
                if (!columns.ContainsKey(name))
                    throw new ArgumentException($"Table '{table.Name}' has an index over '{name}', which is not one of its columns.");
                if (!indexed.Add(name))
                    throw new ArgumentException($"Table '{table.Name}' has an index naming '{name}' twice.");
            }
            var over = string.Join(", ", index.Columns);
            if (!indexes.Add(over))
                throw new ArgumentException($"Table '{table.Name}' has two indexes over ({over}).");
        }
    }

    private static void CheckDefault(string table, string column, SaveColumnType type, string text)
    {
        var unreadable = $"Table '{table}', column '{column}' has default '{text}', which does not read as {type}.";
        string canonical;
        try
        {
            canonical = Canonical(type, text) ?? throw new ArgumentException(unreadable);
        }
        catch (JsonException e)
        {
            throw new ArgumentException(unreadable, e);
        }

        if (type is SaveColumnType.Float32 or SaveColumnType.Float64 && canonical == "NaN")
            throw new ArgumentException($"Table '{table}', column '{column}' has default '{text}'; NaN is refused.");
        if (canonical != text)
            throw new ArgumentException(
                $"Table '{table}', column '{column}' has default '{text}', which is not canonical; write '{canonical}'.");
    }

    /// <summary>The text <paramref name="text"/>'s value prints as, or null when it is no value of the type.</summary>
    private static string? Canonical(SaveColumnType type, string text)
    {
        const NumberStyles integer = NumberStyles.AllowLeadingSign;
        var invariant = CultureInfo.InvariantCulture;
        return type switch
        {
            SaveColumnType.Boolean => bool.TryParse(text, out var b) ? (b ? "true" : "false") : null,
            SaveColumnType.Int16 => short.TryParse(text, integer, invariant, out var s) ? s.ToString(invariant) : null,
            SaveColumnType.Int32 => int.TryParse(text, integer, invariant, out var i) ? i.ToString(invariant) : null,
            SaveColumnType.Int64 => long.TryParse(text, integer, invariant, out var l) ? l.ToString(invariant) : null,
            SaveColumnType.Float32 => float.TryParse(text, NumberStyles.Float, invariant, out var f) ? f.ToString("R", invariant) : null,
            SaveColumnType.Float64 => double.TryParse(text, NumberStyles.Float, invariant, out var d) ? d.ToString("R", invariant) : null,
            SaveColumnType.Text => text,
            SaveColumnType.Guid => Guid.TryParse(text, out var g) ? g.ToString("D") : null,
            SaveColumnType.Json => CompactJson(text),
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, "No canonical text for this column type."),
        };
    }

    /// <summary>The JSON without insignificant whitespace; throws <see cref="JsonException"/> on text that is no JSON.</summary>
    private static string CompactJson(string text)
    {
        using (var document = JsonDocument.Parse(text))
        using (var stream = new MemoryStream())
        {
            using (var writer = new Utf8JsonWriter(stream))
                document.RootElement.WriteTo(writer);
            return Encoding.UTF8.GetString(stream.ToArray());
        }
    }
}
