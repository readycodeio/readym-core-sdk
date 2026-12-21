using System.Collections.Generic;
using System.ComponentModel;

namespace ReadyM.Api.Saves.Database.Schema;

/// <summary>An index, ascending over <see cref="Columns"/> in order. Its real name is the core's.</summary>
/// <exclude />
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed record IndexModel(IReadOnlyList<string> Columns, bool Unique);
