using System.Collections;

namespace ReadyM.SDK.Entities;

/// <summary>Walks a query by entity for a script, whose loop has no way to ask for it by name.</summary>
internal interface IEntityWalkProvider
{
    IEnumerable Walk();
}
