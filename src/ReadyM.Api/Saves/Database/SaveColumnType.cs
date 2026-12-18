using System.ComponentModel;

namespace ReadyM.Api.Saves.Database;

/// <summary>The portable column types a saved field maps to; every dialect stores each of them.</summary>
/// <exclude />
[EditorBrowsable(EditorBrowsableState.Never)]
public enum SaveColumnType
{
    /// <summary>A bool.</summary>
    Boolean = 1,

    /// <summary>A 16-bit signed integer.</summary>
    Int16 = 2,

    /// <summary>A 32-bit signed integer.</summary>
    Int32 = 3,

    /// <summary>A 64-bit signed integer.</summary>
    Int64 = 4,

    /// <summary>A 32-bit float.</summary>
    Float32 = 5,

    /// <summary>A 64-bit float.</summary>
    Float64 = 6,

    /// <summary>Text, stored as UTF-8.</summary>
    Text = 7,

    /// <summary>A guid.</summary>
    Guid = 8,

    /// <summary>Nested data serialized as JSON text.</summary>
    Json = 9,
}
