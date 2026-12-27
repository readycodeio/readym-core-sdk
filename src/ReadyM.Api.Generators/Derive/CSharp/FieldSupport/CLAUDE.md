# Field support

`ICSharpFieldTypeSupportImpl` says how one kind of field behaves in a networked component. Saves have no field support: they go
straight to type serialization. The other jobs are in [the parent's table](../CLAUDE.md).

- **Belongs here:** accessors, the changed check, dirty and api flags, conflict checks, delta, dispose.
- **Does not:** any line that writes or reads the value. Call `context.EmitSerializeVar` / `EmitDeserializeVar`.

## Adding a kind of field `2026-12-27-field-new-kind`

1. Only when it behaves differently from the existing kinds. A type that only needs to be written needs a
   [type impl](../Serialization/CLAUDE.md), and any `IEquatable` field is already supported here.
2. Derive from `CSharpFieldTypeSupportImplBase`, or `NativeContainerFieldTypeSupportImplBase` for a collection.
3. Add it to `CSharpFieldSupportImpls` in the registry. The first impl that supports the type wins, so put it before a more
   general one.

A concern other than how a field behaves gets [its own hierarchy](../CLAUDE.md), not a method on this interface.

## Tests `2026-12-27-field-tests`

`DeriveINetworkedComponent*Tests` in `ReadyM.Api.Generators.Tests`: a new kind needs its dirty tracking, snapshot and delta covered.
