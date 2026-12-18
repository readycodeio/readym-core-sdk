using System.Runtime.CompilerServices;

// V1 SDK. Until mod loading discovers and registers the attributed declarations, the tests wire the
// client services by hand and so need the implementations behind IEntityApi and IEntities.
[assembly: InternalsVisibleTo("ReadyM.SDK.Tests")]
[assembly: InternalsVisibleTo("ReadyM.SDK.Tests.Benchmarks")]
[assembly: InternalsVisibleTo("WukongMp.Sdk")]
[assembly: InternalsVisibleTo("OblivionMpCSharpMod")]
[assembly: InternalsVisibleTo("ReadyM.Client.ModLoading")]
[assembly: InternalsVisibleTo("WukongMp.Api")]

// The relay's test clients build a client's world the way a game does.
[assembly: InternalsVisibleTo("ReadyM.Relay.Tests")]
[assembly: InternalsVisibleTo("ReadyM.Relay.Accounting.Tests")]

// The relay client in Relay/ is internal; the games' client SDKs drive it.
[assembly: InternalsVisibleTo("OblivionMP.SDK")]
[assembly: InternalsVisibleTo("WukongMp.Tests")]

// A headless stand-in for a game client, for load testing a relay: it drives the relay client the way a game does.
[assembly: InternalsVisibleTo("ReadyM.FakeClient")]
