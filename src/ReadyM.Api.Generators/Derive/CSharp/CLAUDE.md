# C# component generation

The network, save and RPC generators build their code from the impls listed in
[`CSharpFieldSupportRegistry`](CSharpFieldSupportRegistry.cs).

## Four jobs `2026-12-27-csharp-three-jobs`

| Job | Where | Decides | Never |
|---|---|---|---|
| Field support | [`FieldSupport/`](FieldSupport/CLAUDE.md) | How a field behaves in a component: getter, setter, dirty flag, delta | Decides how the value is written |
| Type serialization | `ICSharpTypeSerializationImpl` in [`Serialization/`](Serialization/CLAUDE.md) | What kind of type a value is and what it is made of | Holds a line that writes or reads, or the name of a format's method |
| RPC parameter | `ICSharpRpcParameterImpl` in [`RpcParameters/`](RpcParameters/) | How an RPC hands a parameter to its handler: a shape's lookup, the memory a collection is read into | Decides how a value is written |
| Codec | `ICSharpSerializationCodec` in [`Serialization/`](Serialization/CLAUDE.md) | The format: every line that writes or reads | Looks at what kind of type it was given, or decides whether it is supported |

If a change needs one job to ask a question of another, it is in the wrong place.

## The lists `2026-12-27-csharp-lists`

- The network and saves each have a list of type impls: the common ones plus their own. Each side has its own visitors.
- What a value or an RPC parameter is made of comes from the network's value list, which has no native collections: their memory
  needs an owner, which is a component, or the handler class of an RPC. Only that list has nullables: a component's field cannot
  be one.
- A side supports a type when its list has an impl for it. Do not add a "can this be sent" method anywhere: ask that side's
  visitor for an impl.
- A type no list supports becomes an `#error` in the generated code, never a throw. For an RPC parameter the contract generator
  reports it, with [`RpcParameterRules`](RpcParameters/RpcParameterRules.cs).

## Adding a concern `2026-12-27-csharp-new-concern`

A new concern is a new hierarchy with its own interface, impls and visitor, beside these. It hands each value to the type
serialization visitor instead of testing types itself. Do not add a method to an existing interface for it.

## Tests `2026-12-27-csharp-tests`

From the repo's `src` folder: `dotnet test ReadyM.Api.Generators.Tests` and `dotnet test ReadyM.SDK.Tests`. For a refactoring,
also build with `-p:EmitCompilerGeneratedFiles=true` before and after, and compare the files under `obj/**/generated`.
