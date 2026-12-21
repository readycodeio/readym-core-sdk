using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text.Json;

namespace ReadyM.Api.Saves.Database.Schema;

/// <summary>An owner's tables as the database holds them, each with the real name its save name resolved to.</summary>
/// <exclude />
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed record SchemaSnapshot(IReadOnlyList<SnapshotTable> Tables)
{
    /// <summary>The snapshot of an owner never synced.</summary>
    public static SchemaSnapshot Empty { get; } = new(Array.Empty<SnapshotTable>());

    /// <summary>The snapshot as JSON.</summary>
    public string ToJson() => JsonSerializer.Serialize(this, SchemaJsonContext.Default.SchemaSnapshot);

    /// <summary>Reads a snapshot; throws <see cref="JsonException"/> on anything that is not one.</summary>
    public static SchemaSnapshot FromJson(string json)
        => JsonSerializer.Deserialize(json, SchemaJsonContext.Default.SchemaSnapshot)
           ?? throw new JsonException("The JSON holds null, not a schema snapshot.");
}

/// <summary>One table of a snapshot: its real name in the database, and the table under its save name.</summary>
/// <exclude />
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed record SnapshotTable(string RealName, TableModel Table);
