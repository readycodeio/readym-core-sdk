using System.Runtime.CompilerServices;

// The internal contracts: for the host that implements them and the mod-side SDKs that call them, never for a mod
[assembly: InternalsVisibleTo("ReadyM.Relay.Server")]
[assembly: InternalsVisibleTo("ReadyM.Relay.Tests")]
[assembly: InternalsVisibleTo("ReadyM.SDK.Server")]
[assembly: InternalsVisibleTo("ReadyM.Abi.Runtime.Tests")]
