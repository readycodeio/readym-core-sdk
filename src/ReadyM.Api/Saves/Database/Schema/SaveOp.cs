using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ReadyM.Api.Saves.Database.Schema;

/// <summary>
/// One schema operation of the closed set, tables named by their save name; the core resolves real names. Only the
/// additive operations exist so far.
/// </summary>
/// <exclude />
[EditorBrowsable(EditorBrowsableState.Never)]
[JsonPolymorphic(TypeDiscriminatorPropertyName = "op")]
[JsonDerivedType(typeof(CreateTableOp), "create_table")]
[JsonDerivedType(typeof(AddColumnOp), "add_column")]
[JsonDerivedType(typeof(CreateIndexOp), "create_index")]
public abstract record SaveOp
{
    /// <summary>The operations as JSON.</summary>
    public static string ToJson(IReadOnlyList<SaveOp> operations)
        => JsonSerializer.Serialize(operations, SchemaJsonContext.Default.IReadOnlyListSaveOp);

    /// <summary>Reads operations; an operation outside the set throws <see cref="JsonException"/>.</summary>
    public static IReadOnlyList<SaveOp> ListFromJson(string json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, SchemaJsonContext.Default.IReadOnlyListSaveOp)
                   ?? throw new JsonException("The JSON holds null, not a list of operations.");
        }
        catch (NotSupportedException e)
        {
            // System.Text.Json reports an operation without its "op" discriminator this way, not as a JsonException.
            throw new JsonException($"An operation is not one of the set: {e.Message}", e);
        }
    }
}

/// <summary>Creates a table with its columns and key; its indexes are operations of their own.</summary>
/// <exclude />
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed record CreateTableOp(string Table, IReadOnlyList<ColumnModel> Columns, IReadOnlyList<string> Key) : SaveOp;

/// <summary>Adds a column, nullable or with a default, to an existing table.</summary>
/// <exclude />
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed record AddColumnOp(string Table, ColumnModel Column) : SaveOp;

/// <summary>Creates an index on an existing table.</summary>
/// <exclude />
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed record CreateIndexOp(string Table, IndexModel Index) : SaveOp;
