using System.Collections.Generic;

namespace ReadyM.Api.Saves;

internal interface ISaveDiagnosticCollector
{
    void Report(SaveDiagnostic diagnostic);
    IReadOnlyList<SaveDiagnostic> Diagnostics { get; }
}
