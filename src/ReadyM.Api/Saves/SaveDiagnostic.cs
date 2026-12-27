using ReadyM.Api.ECS.Values;

namespace ReadyM.Api.Saves;

internal readonly record struct SaveDiagnostic(
    SaveDiagnosticPhase Phase,
    SaveDiagnosticCode Code,
    PersistentId? PersistentId,
    int? RuntimeEntityId,
    string? ComponentName);
