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
READYM058 | ReadyM | Error | SdkClientCompanion or SdkServerCompanion is stated in a project that is not a shared one.
READYM059 | ReadyM | Error | A referenced shared assembly names a companion this project does not reference.
READYM060 | ReadyM | Error | A side member is used where it is not available; the message says why and what to do.
READYM061 | ReadyM | Error | A shared assembly names this project its client (server) companion, and this project has no client (server) side.
READYM062 | ReadyM | Error | A shared project's shapes have members of a side and it names no companion for that side.
READYM063 | ReadyM | Error | A plain foreach over a query has no walk by view; the message says why and what to write.
READYM064 | ReadyM | Error | Two assemblies declare a shape of the same full name, and this project generates the side members of both.
READYM065 | ReadyM | Error | An archetype or a mixin states a Replication that shapes do not support.
READYM066 | ReadyM | Error | An archetype or a mixin is nested in a type or is a record, where nothing is generated for it.
READYM067 | ReadyM | Error | An attribute that is about a value of a shape is put on a computed property.

### Removed Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|------
READYM001 | ReadyM | Warning | The chunk types are written out in the generated code, so a missing one is a compile error rather than a report.
READYM010 | ReadyM | Error | [Replicated] is gone: a shape over an explicit component states the component's Replication instead (READYM015).
READYM036 | ReadyM | Error | [Replicated] is gone: an archetype states Networked and Replication on [Archetype].
