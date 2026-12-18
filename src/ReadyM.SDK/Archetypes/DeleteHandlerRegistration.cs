using System.ComponentModel;

namespace ReadyM.SDK.Archetypes;

/// <summary>An entity handler that runs just before an entity of its shape goes, registered as its own DI collection.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class DeleteHandlerRegistration(ComponentSet shape, bool declaredByShape)
    : EntityHandlerRegistration(shape, declaredByShape);
