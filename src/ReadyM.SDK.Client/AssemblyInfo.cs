using System.Runtime.CompilerServices;

// Moved to ReadyM.SDK, which the managed mod side shares; games built against this assembly still find it here.
[assembly: TypeForwardedTo(typeof(ReadyM.SDK.Client.ReplicatedShapeRegistration))]

// V1 SDK. Until mod loading discovers and registers the attributed declarations, the tests wire the
// client services by hand and so need the implementations behind IEntityApi and IEntities.
[assembly: InternalsVisibleTo("ReadyM.SDK.Tests")]
[assembly: InternalsVisibleTo("ReadyM.SDK.Tests.Benchmarks")]
[assembly: InternalsVisibleTo("WukongMp.Sdk")]
[assembly: InternalsVisibleTo("OblivionMpCSharpMod")]
[assembly: InternalsVisibleTo("WukongMp.Api")]

// The relay's test clients register archetypes the way a game does, through ShapeArchetypeRegistrationFixMe.
[assembly: InternalsVisibleTo("ReadyM.Relay.Tests")]
[assembly: InternalsVisibleTo("ReadyM.Relay.Accounting.Tests")]

// The relay client in Relay/ is internal; the games' client SDKs drive it.
[assembly: InternalsVisibleTo("OblivionMP.SDK")]
[assembly: InternalsVisibleTo("WukongMp.Tests")]

// A headless stand-in for a game client, for load testing a relay: it drives the relay client the way a game does.
[assembly: InternalsVisibleTo("ReadyM.FakeClient")]
