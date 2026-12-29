# ReadyM Core SDK

Game-agnostic runtime that ReadyM's per-game multiplayer SDKs are built on: an ECS, an RPC
layer with source-generated handlers, the relay client and server SDKs, and native interop
primitives.

Nothing here knows about a specific game. The game-specific parts live in their own
repositories, for example [wukongmp-sdk](https://github.com/readycodeio/wukongmp-sdk).

The `develop` branch is the currently worked-on version.
For a stable release, check the tags.

## Not published on its own

There is no `ReadyM.Core` NuGet package. These assemblies ship inside the per-game SDK
packages, distributed by which side of the wire needs them:

```
ReadyM.SDK.Wukong.Common   ReadyM.Api, ReadyM.Api.Multiplayer, ReadyM.Api.Generators, ReadyM.Native
ReadyM.SDK.Wukong.Client   ReadyM.SDK.Client, which carries the relay client
ReadyM.SDK.Wukong.Server   ReadyM.Relay.Server.Sdk
```

That is deliberate. The core SDK has no release cadence of its own, so pairing it with a game
SDK version that never shipped with it is not a state you can reach.

## Build

```bash
git clone --recursive https://github.com/readycodeio/readym-core-sdk.git
dotnet build src/ReadyM.Core.sln
```

`--recursive` matters. One submodule under `src/`:

- `Friflo.Engine.ECS`, our fork of [Friflo.Engine.ECS](https://github.com/friflo/Friflo.Engine.ECS)

[LiteNetLib](https://github.com/RevenantX/LiteNetLib) is a plain NuGet reference, since we carry
no changes to it.

`src/` has its own `Directory.Build.props` and does not inherit from anything above it, so the
projects build the same standalone as they do inside a game SDK checkout.

## Bug reports to ReadyM

The client SDK (`ReadyM.SDK.Client`, namespace `ReadyM.SDK.Client.BugReports`) lets a mod send a bug report to ReadyM.
A mod asks its game's SDK for `IBugReports` and wires
`SendBugReport(title, description, kind, screenshot)` to whatever UI its server has:

- **title**: required, 100 characters at most. **description**: optional, 1000 at most.
- **kind**: `BugReportKind.Ordinary`, `BlocksProgress` or `Exploit`. It goes over the wire as two flags.
- **screenshot**: optional, a PNG of at most 8 MiB. `CaptureScreenshot()` gives the game's window as one.

The call answers with a `BugReportSendResult` and never throws for what was passed or for the network. What the
player is told is the mod's to decide. Reports are spaced out: one sent too soon after the last is `TooSoon`.

The SDK adds the rest and a mod cannot change it: the tails of the log files the game names, as one text, and the
context (game, version, player, server). `BugReportSender` asks the ReadyM API where reports go
(`GET {api}/api/bug-reports/upload-url`) and posts one multipart form there with the parts `report` (JSON),
`screenshot` (PNG) and `logs` (text), each request carrying the launcher's token. Everything is held in memory:
nothing of a report is written to the player's disk, sent or not.

A game's SDK hands in a `BugReportSettings` (the API address and token the launcher gave it, its log files, the
interval) and an `IBugReportContextSource`, and registers the sender as `IBugReports` for its mods. With no API
address or token, a report is `NotConfigured` and nothing is sent.

## SDK attributes and generated code

This is a short overview of the attributes and what they do.

### Archetype / ArchetypeMixin

* `[Archetype]` declares a partial struct an archetype of components. Whether its entities are sent is up to `Networked`, see [Networked and replicated](#networked-and-replicated).
* `[ArchetypeMixin(Replication.X)]` declares a partial struct an archetype mixin, with an underlying ECS component.

Both archetypes and mixins are collectively called "shapes".

Each `public partial` property with `{ get; set; }` results in the following being generated:

* a field on the associated internal component type
* [server] the `get` and `set` accessors of the property, which read and write to the component field
* [client] the `get` and `set` accessors of the property, with the setter throwing (use mapping API instead)

A field of a `NativeList<>` or `NativeDictionary<,>` type is treated as a collection of the underlying type
and must be declared as a `private partial T field { get; }` property.
Accessor methods are generated instead of the standard ones.

A shape with no fields still gets an empty component type generated, so that querying for it is possible.

### Networked and replicated

Whether an entity exists on the other side is decided by its archetype, never by its components:

* `[Archetype]` entities are networked: they get a network identity and an owner (`MetadataComponent`), and are sent to the other players.
* `[Archetype(Networked = false)]` entities stay where they were created, even when they include mixins that replicate elsewhere. Nothing they hold is sent.

A query asks for components, so `Query<RefIdMixin>()` finds both kinds.

Which values travel on a networked entity is up to its shapes. A mixin states it with `[ArchetypeMixin(Replication.X)]`, and
`Replication.None` keeps its values on the side that wrote them. An archetype with values of its own states it with
`[Archetype(Replication = ...)]`. Either takes `Delivery = Delivery.Unreliable` for values that may be dropped.
`[Replicated]` is gone (READYM036).

An archetype crosses the wire as a number, so both sides have to give each one the same id. A game binds its own
archetypes on both sides. For every other networked archetype, the SDK registers one on each side, under the shape's
full name and in name order, before anything creates an entity. That only agrees when both sides load the same
networked archetypes, so declare them in a project both the client and the server load, which is a mod's Common
project. One declared only in client or server code moves the id of every archetype after it, and their entities
arrive on the other side as something else.

### Propagates (outdated)

Specifies the ECS-to-Game and Game-to-ECS propagation behavior of the shape.
The sync between the game state and the ECS is defined in terms of the "Push" and "Pull" operations:

* To "push" a value in the ECS (a field of a shape) means to apply it to the game state, e.g. applying other player's positions to their puppet actors.
* To "pull" a value means to read it from the game state, mirroring it in the ECS. Examples: pulling the player's position from the game to the ECS each frame, or pulling the monster's HP to the ECS when it changes.

An "override" is a forceful write of a value to the ECS, which will then block any "pull" operations until the next "push" operation. 

**Example:** overriding player's position, usually pulled from the game to the ECS each frame, to teleport them.

The `Propagates` attribute specifies a policy that dictates which of these operations are allowed and in which context.

* `Propagation.GameToEcs` - all clients can pull, nobody can push. Used for "views" over game state that would mean nothing when pushed to the game, like a flag that indicates if you are in a specific area.
* `Propagation.EcsToGame` - all clients can push, nobody can pull. No use case as of yet.
* `Propagation.Both` - all clients can push and pull. Used for values that make sense to be collaboratively modified by all clients, like a shared score or a shared resource pool.
* `Propagation.ServerAuthoritative` - nobody can pull or override, everyone can push. Used for values that are completely authoritative on the server, like a PvP tournament state or player's money.
* `Propagation.OwnershipBased` - only the owner can pull or override, everyone else can only push. Used for values that are replicated to others by a specific client, like the player's position or the player's inventory.

This attribute applies to replicated shapes only.

The source generator adds an appropriate marker interface to the generated component type.

### Include / IncludeArchetype

Flattens another shape into the current one, so that all of its fields are treated as if they were declared in the current shape.

Used to compose mixins into archetypes, or to build archetypes on top of other archetypes.

Generated:

* the `get` accessors of the included shape are added to the including shape type
* [server] the `set` accessors of the included shape are added to the including shape type
* [server] the native collection access methods

### Extends

Inverse of `[Includes]`. Placed on the mixin to add it to an archetype, usually declared in another assembly.

Generated:

* extension `get` accessors of the extending mixin are added to the extended archetype type
* [server] the extension `set` accessors and setter methods (for setting in a query)
* [server] extensions for the native collection access methods

### Index

The decorated partial property is treated as a key for the shape in index lookup.
All setters or setter methods are generated in such a way that they update the index when the value changes (writing the whole component to Friflo).

### ExplicitComponent

Used internally to skip generating the underlying component type for a shape, when the component is already declared somewhere else.
Using `[Replicated]` and `[Propagates]` on such a shape is forbidden, since the replication is configured internally, and propagation behavior is already defined on the underlying component type via a marker interface.

### ExplicitCollection

Used internally to mark a field of an ExplicitComponent as a native collection type, so that access methods are generated properly.

### Service

A `sealed partial class` annotated with `[Service]` is always registered as a singleton in DI.

Every available lifetime method is duck-typed, optional, and private. A service may declare:

* `void Update()`, called once per client or server update loop tick
* `void Start()`, called once the game is up and every mod is in
* `void Stop()`, called once before the DI container is disposed, in the reverse of the start order
* `void OnEnabled()`, called just before its update starts ticking
* `void OnDisabled()`, called just after its update stops ticking

A `Time` property is available, with `DeltaTime` (seconds since last update), `Elapsed` (seconds since app start) and `Ticks` (updates so far) fields.

Generated:

* `IUpdatingService` and the `Time` property, when an update was declared, plus the registration that makes the game tick it
* `IStartedService`, when a `Start` or an `OnEnabled` was declared
* `IStoppedService`, when a `Stop` was declared
* a `public bool Enabled { get; }` property, on every service
* DI registration call
* the create handler registrations, one per watched shape

### Enabling and disabling services

Inject `IServices` to switch any service off and on again while the game runs, including one from another mod:

```csharp
[Service]
public sealed partial class ArenaControl(IServices services)
{
    private void Pause() => services.Disable<Regeneration>();
    private void Resume() => services.Enable<Regeneration>();
}
```

A disabled service stops updating, and its create and delete handlers stop running with it. Its `Time` stops too, so it reads when it last ran rather than how long it has been off.

A service that was off while entities came and went never heard about them, so re-sync whatever state it keeps in `OnEnabled` rather than assuming it is still current.

On the server a switch takes effect in the next switch phase, at the start of the next tick: every enable first, then
every disable, and `OnEnabled` and `OnDisabled` run there. An `OnEnabled` that enables another service runs it in the
same phase; an `OnDisabled` that enables one waits for the next tick. `IsEnabled` and `Enabled` read the switched state,
so a request shows only after its phase.

`OnEnabled` runs before the first tick after each switch on, including the game's own start.
`OnDisabled` runs after the last tick before each switch off. Neither runs when the mods end, which is what `Stop` is for.

Disabling one that is already disabled, or enabling one that is already enabled, logs a warning and does nothing.

`Enabled` is read-only.

### UpdateOrder

Placed on the `Update()` method of a service, it specifies the order in which services are updated each tick.

The default priority is 100. Larger priority = executed **later** in the tick.
`Before` and `After` parameters specify constraints against other services, and take precedence over the priority value.

Services with otherwise equal priority are updated in the order they were registered in, which on the server is the mods'
load order. The client still orders them by type name until its services register through the scan.

### CreateHandler

Annotated method defined logic that runs immediately after a component of a given shape is created.
This only applies to creation via the SDK - not for entities received through replication.

// TODO: Allow defining both

An "external" form of `[CreateHandler(typeof(Shape))]` is also supported on a partial class defining a `[Service]`.

Any `[Archetype]` or `[ArchetypeMixin]` can be watched.

There are no guarantees on the order of execution of multiple handlers for the same shape.

### DeleteHandler

Analogous to CreateHandler, but runs immediately before a component of a given shape is deleted. 
Client-side handlers run for everyone, regardless of ownership.

A delete queued inside a query is held until the loop ends, and the handlers run when it is applied.

### ModEntry

A `sealed partial class` annotated with `[ModEntry]` is the entry point of a mod. Its loader creates it right after
this mod's assemblies load and before the next mod's, so its constructor takes nothing.

An optional `private void Register(IDependencyRegistrar services)` runs after every mod's declarations and before
anything is resolved: it registers the mod's services. An optional `private void Init(IDependencyResolver services)`
runs after every registration and before any service starts (hosted services, `OnScopeStart`, the first tick): it
resolves what the mod uses and late-binds it, and every service is resolvable there.

A `public string ModDirectory { get; }` property is available, which points to the mod's root directory on disk.

### ModConfig

A `sealed partial class` annotated with `[ModConfig]` is a configuration class for a mod.

A "config.json" file (you can override the name) is automatically loaded from the mod's root directory
and deserialized into the class, which is registered in DI.

### RpcContracts

A `static partial class` annotated with `[RpcContracts]`, declared in a mod's Common project, is
one set of RPCs. Each one is a `static partial void` whose name is the RPC and whose parameters are the
payload, marked with the direction it travels:

```csharp
[RpcContracts]
public static partial class CoopRpcContracts
{
    [ClientToServer] public static partial void ScaleBossHp(int percent);
    [ServerToClient] public static partial void BossHpScaled(int percent);
    [ClientToClients(RelayMode.AreaOfInterestAll)] public static partial void Wave(int kind);
}
```

One name is one wire code, so a request and its response share a name and may carry different payloads.
A name is either routed through the server or relayed between clients, never both: each set's two kinds
are numbered as separate blocks, and a code is read by its block, so mixing them under one name is refused.

Implementing a set is a `partial class` annotated with `[RpcHandlersFor(typeof(TheContracts))]`, on
the client, on the server, or both. It needs no base class and may implement any subset of the stubs:

```csharp
[RpcHandlersFor(typeof(CoopRpcContracts))]
public partial class CoopRpc
{
    partial void OnBossHpScaled(int percent) { }

    partial void OnWave(PlayerId sender, int kind) { }
}
```

What each direction generates:

| Direction | On the client | On the server |
| --- | --- | --- |
| `[ClientToServer]` | `SendX(payload)` | `partial void OnX(RpcContext context, payload)` |
| `[ServerToClient]` | `partial void OnX(payload)` | `SendX(PlayerId recipient, payload)` |
| `[ClientToClients(mode)]` | `SendX(payload)` **and** `partial void OnX(PlayerId sender, payload)` | nothing |

A peer-to-peer RPC never reaches a mod on the server: the relay forwards it by the `RelayMode` the
contract named, and every client that receives it runs its own `OnX`. The sender is passed in because
it is the one thing a receiver cannot work out for itself. Nothing is sent before the relay has given
this client a player id.

`RelayMode` picks who hears it: `AreaOfInterestOthers`, `AreaOfInterestAll`, `GlobalOthers` or
`GlobalAll`. The others on the enum are not part of the public API and are refused.

What a parameter may be:

| Kind | Types |
| --- | --- |
| A value | primitives, `string`, enums, `System.Numerics` vectors, native strings, ids such as `PlayerId`, structs that implement `INetworkSerializable` |
| A nullable value | any of these with a `?`, such as `int?`, `PlayerId?` or `SomeStruct?`, also as a member of an `INetworkSerializable` struct. Null arrives as null, except for `string?`: a null string arrives as an empty one |
| An entity | a networked archetype or a replicated mixin, nullable when it may be left out |
| A collection of values | `IReadOnlyList<T>`, `IReadOnlyDictionary<K, V>`, `NativeList<T>.ReadOnly`, `NativeDictionary<K, V, H>.ReadOnly`. The items of the first two may be nullable, a key may not. `IReadOnlyList<T>?` and `IReadOnlyDictionary<K, V>?` are allowed, and null arrives as an empty collection |

A handler gets a collection only for the duration of the call: the next message fills the same memory again,
so copy a collection to keep it.

Sending never throws because of an entity. A default value, a deleted entity and one that is not networked are all sent as
no entity: a nullable parameter then arrives as null, and any other as an entity that is not here.

An entity a message names may be gone where it arrives, or be something else. The handler then runs with the default
value, whose `IsValid` is false, or with null for a nullable parameter. `[RpcInvalidArg]` on the contract's parameter
changes that:

```csharp
[ClientToServer] public static partial void Mark(
    Hero hero,                                                       // the handler runs, hero.IsValid may be false
    [RpcInvalidArg(RpcArgMode.Skip)] Hero target,                    // the handler does not run
    [RpcInvalidArg(RpcArgMode.Report, LogLevel.Error)] Hero? guard); // it does not run, and that is logged
```

A message that is cut short or otherwise broken never reaches a handler. It is logged and dropped.

A class carrying `[RpcHandlersFor]` is registered as a singleton in DI automatically, the way a
`[Service]` is.

