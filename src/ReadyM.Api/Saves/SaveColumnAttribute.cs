using System;
using System.ComponentModel;
using ReadyM.Api.Saves.Database;

namespace ReadyM.Api.Saves;

/// <summary>
/// On a value type whose own save code writes exactly one scalar: a field of the type is stored in one column of
/// <see cref="Type"/>, filled by that save code, instead of a JSON column.
/// </summary>
/// <exclude />
[EditorBrowsable(EditorBrowsableState.Never)]
[AttributeUsage(AttributeTargets.Struct, Inherited = false)]
public sealed class SaveColumnAttribute(SaveColumnType type) : Attribute
{
    /// <summary>The column's type: Boolean, an integer, a float or Text.</summary>
    public SaveColumnType Type { get; } = type;
}
