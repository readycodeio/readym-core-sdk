namespace ReadyM.Api.Saves;

internal enum SaveDiagnosticCode
{
    // Write
    DroppedNonPersistedReference,
    DroppedCrossLayerReference,
    MissingPlayerOwner,
    NoScopeForLayer,

    // Load
    UnknownComponentType,
    ComponentNotOnArchetype,
    UnresolvedEntityReference,
    InvalidSavedScope,
    DuplicatePersistentId,
}
