using System.ComponentModel;

namespace ReadyM.Api.Saves.Database.Schema;

/// <summary>
/// One column under its real name. <see cref="Default"/> is the canonical invariant text of a value of
/// <see cref="Type"/> ("0", "1.5", "true", "", "[]"), or null for none.
/// </summary>
/// <exclude />
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed record ColumnModel(string Name, SaveColumnType Type, bool Nullable, string? Default);
