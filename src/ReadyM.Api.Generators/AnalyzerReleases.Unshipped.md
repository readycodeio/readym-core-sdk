; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|------
READYM047 | ReadyM | Error | A shape marks more than one value with [Index].
READYM048 | ReadyM | Error | [Tag] is put on a mixin rather than an archetype.
READYM049 | ReadyM | Error | [Extends] is put on an archetype rather than a mixin.
READYM050 | ReadyM | Error | Delivery is stated on a shape that sends nothing of its own.
READYM054 | ReadyM | Warning | A server writes a property its archetype's [WriteAdvice] advises against writing directly.
READYM055 | ReadyM | Error | A mod entry point's Register cannot be called by the scan.
READYM056 | ReadyM | Error | A mod entry point's constructor takes parameters.
READYM057 | ReadyM | Error | SdkRuntime is not one of the allowed values.
READYM058 | ReadyM | Error | SdkCompanionOf is stated in a project that is for neither the client nor the server.
READYM059 | ReadyM | Error | SdkCompanionOf names an assembly the project does not reference.
READYM060 | ReadyM | Error | SdkCompanionOf names an assembly that does not give the project InternalsVisibleTo.

### Removed Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|------
READYM001 | ReadyM | Warning | The chunk types are written out in the generated code, so a missing one is a compile error rather than a report.
READYM010 | ReadyM | Error | [Replicated] is gone: a shape over an explicit component states the component's Replication instead (READYM015).
READYM036 | ReadyM | Error | [Replicated] is gone: an archetype states Networked and Replication on [Archetype].
