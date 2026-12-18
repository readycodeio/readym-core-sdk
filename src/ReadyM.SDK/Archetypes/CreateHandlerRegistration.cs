using System.ComponentModel;

namespace ReadyM.SDK.Archetypes;

/// <summary>An entity handler that runs as an entity of its shape is created, registered as its own DI collection.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class CreateHandlerRegistration(ComponentSet shape, bool declaredByShape)
    : EntityHandlerRegistration(shape, declaredByShape);
