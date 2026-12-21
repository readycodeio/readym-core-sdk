using System.Collections.Generic;
using System.ComponentModel;
using System.Text.Json;

namespace ReadyM.Api.Saves.Database.Schema;

/// <summary>An owner's tables as its code declares them: the core's from its components, a mod's from its declarations.</summary>
/// <exclude />
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed record SchemaModel(IReadOnlyList<TableModel> Tables)
{
    /// <summary>The model as JSON.</summary>
    public string ToJson() => JsonSerializer.Serialize(this, SchemaJsonContext.Default.SchemaModel);

    /// <summary>Reads a model; throws <see cref="JsonException"/> on anything that is not one.</summary>
    public static SchemaModel FromJson(string json)
        => JsonSerializer.Deserialize(json, SchemaJsonContext.Default.SchemaModel)
           ?? throw new JsonException("The JSON holds null, not a schema model.");
}
