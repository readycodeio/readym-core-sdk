using System.ComponentModel;

namespace ReadyM.Api.Saves.Database;

/// <summary>One column of a table: its real name, its type, and whether it takes NULL.</summary>
/// <exclude />
[EditorBrowsable(EditorBrowsableState.Never)]
public readonly struct ColumnDescriptor(string name, SaveColumnType type, bool nullable)
{
    /// <summary>The column's name in the database, <c>[a-z0-9_]</c> only.</summary>
    public readonly string Name = name;

    /// <summary>The column's type.</summary>
    public readonly SaveColumnType Type = type;

    /// <summary>Whether the column takes NULL. Key columns never do.</summary>
    public readonly bool Nullable = nullable;
}
