using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("ReadyM.Client.ModLoading")]
[assembly: InternalsVisibleTo("ReadyM.Api.Tests")]
// The generator tests compile generated code under this name; it uses the SDK's internal save extensions, as a
// component's own assembly does.
[assembly: InternalsVisibleTo("ReadyM.Api.Generators.Tests.Dynamic")]
[assembly: InternalsVisibleTo("ReadyM.SDK.Tests.Benchmarks")]
[assembly: InternalsVisibleTo("ReadyM.Api.Multiplayer")]
[assembly: InternalsVisibleTo("ReadyM.Relay.Server")]
[assembly: InternalsVisibleTo("ReadyM.Relay.Server.ModLoading")]
[assembly: InternalsVisibleTo("ReadyM.Relay.Server.Sdk")]
[assembly: InternalsVisibleTo("WukongMp.Sdk")]
[assembly: InternalsVisibleTo("ReadyM.Relay.Server.Wukong")]
[assembly: InternalsVisibleTo("ReadyM.Relay.Server.Oblivion")]
[assembly: InternalsVisibleTo("ReadyM.Relay.Web")]
[assembly: InternalsVisibleTo("ReadyM.Relay.Tests")]
[assembly: InternalsVisibleTo("ReadyM.Relay.Tests.FreshProcess")]
[assembly: InternalsVisibleTo("ReadyM.Relay.Tests.Benchmarks")]
[assembly: InternalsVisibleTo("ReadyM.Relay.Accounting.Tests")]
[assembly: InternalsVisibleTo("ReadyM.Wukong.Common")]
[assembly: InternalsVisibleTo("WukongMp.Api")]
[assembly: InternalsVisibleTo("ReadyM.SDK")]
[assembly: InternalsVisibleTo("ReadyM.SDK.Tests")]
[assembly: InternalsVisibleTo("ReadyM.SDK.Client")]
[assembly: InternalsVisibleTo("ReadyM.SDK.Server")]
[assembly: InternalsVisibleTo("ReadyM.SDK.TestHarness")]
[assembly: InternalsVisibleTo("OblivionMpCSharpMod")]
[assembly: InternalsVisibleTo("WukongMp.Sdk")]
[assembly: InternalsVisibleTo("OblivionMP.SDK")]
[assembly: InternalsVisibleTo("OblivionMP.SDK.Common")]
[assembly: InternalsVisibleTo("WukongMp.Tests")]
[assembly: InternalsVisibleTo("ReadyM.Relay.Common.Oblivion")] // TODO: Change name to ReadyM.Oblivion.Common

// A headless stand-in for a game client, for load testing a relay: it composes a client's ECS world by hand.
[assembly: InternalsVisibleTo("ReadyM.FakeClient")]
[assembly: InternalsVisibleTo("ReadyM.FakeClient.Tests")]
