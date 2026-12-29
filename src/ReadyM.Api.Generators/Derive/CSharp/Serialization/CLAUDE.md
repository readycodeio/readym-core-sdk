# Type serialization

Two jobs live here and stay apart: the impls recognize a type, the codecs write it. See
[the parent's table](../CLAUDE.md).

- **An impl** has `Supports` and calls the codec method for what it found; a collection's impl also visits its items. If it
  contains `writer.`, `reader.` or a name like `WriteNetwork`, that line belongs in a codec.
- **A codec** writes the line it is asked for. If it tests which kind of type it has, that test belongs in an impl's `Supports`.

## First decide which side `2026-12-27-type-which-side`

| Folder | Holds |
|---|---|
| `Common/` | Impls every side has. Structure only |
| `Network/` | Impls only the network list has, and the network codecs |
| `Save/` | Impls only the save list has, and the save codec |

An impl goes to `Common/` only if every codec can write what it supports and it names no format's interface. Otherwise it goes to
the side that needs it. The lists in [the registry](../CSharpFieldSupportRegistry.cs) have the same names: add the impl to the one of
its folder. Interfaces, base classes, contexts and the fallback stay in this folder.

A new side is a new folder, a new list with its visitors, and a new codec.

## A network read may fail `2026-12-29-type-read-may-fail`

A broken message, one that is too short for example, is an answer and not an exception: `TryReadNetwork` is false and the value
stays as it was. The network codecs collect the answers in the local `ok` of the method they write into. That method reads
everything into locals, returns when `ok` is false, and assigns after that. An entity that is not here is no failure: it is read
as none. An id is never looked up.

## Adding a kind of type `2026-12-27-type-new-kind`

1. If its values write themselves, derive from `SerializableTypeSerializationImplBase` and write only `Supports`. The codecs
   call `WriteNetwork`/`TryReadNetwork` or `WriteSave`/`ReadSave`, so the type needs those, as members or as extensions like
   `VectorSerializationExtensions` and `VectorSaveExtensions`. No codec changes.
2. Otherwise derive from `CSharpTypeSerializationImplBase` and call the codec method that fits. Add a codec method only when
   the formats lay the value out differently, as they do for native strings.

A network encoding for marked fields, like `[Interned]`, is a codec that wraps the network one and changes only the methods it
needs. A concern other than writing values gets [its own hierarchy](../CLAUDE.md).

## Tests `2026-12-27-type-tests`

`TypeSerializationTests` in `ReadyM.Api.Generators.Tests`: add the type to `Support`, with the impl expected on each side.
