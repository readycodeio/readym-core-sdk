using System.ComponentModel;
using ReadyM.SDK.Entities;

namespace ReadyM.SDK.Archetypes;

/// <summary>One entity handler as the scan registers it: the shape it reacts to, and the call.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class EntityHandlerRegistration(ComponentSet shape, bool declaredByShape)
{
    internal ComponentSet Shape { get; } = shape;

    // True for the shape's own [CreateHandler] / [DeleteHandler], at most one per shape, which runs first on create and
    // last on delete; false for a [Service] method watching the shape
    internal bool DeclaredByShape { get; } = declaredByShape;

    protected internal abstract void Run(in EntityHandle handle);
}
