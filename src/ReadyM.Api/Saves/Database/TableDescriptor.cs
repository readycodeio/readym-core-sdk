using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace ReadyM.Api.Saves.Database;

/// <summary>
/// One table as the database sees it: its real name, key columns first. Validated on construction, so no dialect
/// meets an empty name, a nullable key or a duplicate column.
/// </summary>
/// <exclude />
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class TableDescriptor
{
    /// <summary>Creates the descriptor; throws <see cref="ArgumentException"/> when it breaks a rule.</summary>
    public TableDescriptor(string name, ColumnDescriptor[] key, ColumnDescriptor[] values)
    {
        CheckName(name, "Table");
        if (key.Length == 0)
            throw new ArgumentException($"Table '{name}' has no key column.", nameof(key));

        var columns = new ColumnDescriptor[key.Length + values.Length];
        key.CopyTo(columns, 0);
        values.CopyTo(columns, key.Length);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < columns.Length; i++)
        {
            var column = columns[i];
            if (column.Name is null)
                throw new ArgumentException($"Table '{name}', column {i} is a default ColumnDescriptor.", nameof(values));
            CheckName(column.Name, $"Table '{name}', column");
            if (!Enum.IsDefined(typeof(SaveColumnType), column.Type))
                throw new ArgumentException($"Table '{name}', column '{column.Name}' has an undefined type {(int)column.Type}.");
            if (i < key.Length && column.Nullable)
                throw new ArgumentException($"Table '{name}', key column '{column.Name}' is nullable.", nameof(key));
            if (!seen.Add(column.Name))
                throw new ArgumentException($"Table '{name}' has column '{column.Name}' twice.");
        }

        Name = name;
        KeyCount = key.Length;
        Columns = columns;
    }

    /// <summary>The table's name in the database, <c>[a-z0-9_]</c> only.</summary>
    public string Name { get; }

    /// <summary>How many of <see cref="Columns"/>, from the first, are the key.</summary>
    public int KeyCount { get; }

    /// <summary>The key columns, then the value columns.</summary>
    public IReadOnlyList<ColumnDescriptor> Columns { get; }

    /// <summary>The longest name every database takes as it is; longer save names are hashed below it.</summary>
    public const int MaxNameLength = DatabaseNameHelper.MaxLength;

    internal static void CheckName(string name, string what)
    {
        if (name.Length == 0)
            throw new ArgumentException($"{what} name '{name}' is empty.");
        if (name.Length > MaxNameLength)
            throw new ArgumentException($"{what} name '{name}' has {name.Length} characters; the limit is {MaxNameLength}.");
        foreach (var c in name)
        {
            if (c is not ((>= 'a' and <= 'z') or (>= '0' and <= '9') or '_'))
                throw new ArgumentException($"{what} name '{name}' has '{c}'; names are [a-z0-9_] only.");
        }
    }
}
