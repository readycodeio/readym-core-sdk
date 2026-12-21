using System.Collections.Generic;
using System.ComponentModel;

namespace ReadyM.Api.Saves.Database.Schema;

/// <summary>One table under its save name; <see cref="Key"/> names its key columns, in key order.</summary>
/// <exclude />
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed record TableModel(
    string Name,
    IReadOnlyList<ColumnModel> Columns,
    IReadOnlyList<string> Key,
    IReadOnlyList<IndexModel> Indexes);
