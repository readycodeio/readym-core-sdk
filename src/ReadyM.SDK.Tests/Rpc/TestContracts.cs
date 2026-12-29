using ReadyM.Api.Multiplayer.Protocol.Enums;
using ReadyM.Api.Multiplayer.RPC;
using ReadyM.SDK.TestHarness;
using ReadyM.SDK.Tests.ExternalMod;

namespace ReadyM.SDK.Tests.Rpc;

/// <summary>Sealed contract registries, for tests that build a host's handlers and coordinators by hand.</summary>
internal static class TestContracts
{
    /// <summary>The set of the one event a test declares by hand. Alone in its registry, its codes are not moved.</summary>
    public const string HandwrittenSet = HandwrittenEvent.NetworkedEventManifest.Id;

    public static RpcContractRegistry OfHandwrittenEvent() => Sealed([typeof(HandwrittenEvent.NetworkedEventManifest)]);

    /// <summary>The external mod's sets, behind another mod's, so that none of their offsets is 0.</summary>
    public static RpcContractRegistry OfExternalMod() => Sealed([typeof(EarlierMod.ServerRpcManifest)], ExternalModTypes);

    public static RelayMessageCode ExternalModRpc(RelayMessageCode codeInSet)
        => codeInSet + OfExternalMod().GetOffset(RpcContractKind.ServerRpc, ServerRpcManifest.Id);

    public static RelayMessageCode ExternalModEvent(RelayMessageCode codeInSet)
        => codeInSet + OfExternalMod().GetOffset(RpcContractKind.NetworkedEvent, NetworkedEventManifest.Id);

    public static Type[] ExternalModTypes => typeof(ServerRpcManifest).Assembly.GetTypes();

    /// <summary>A client's registry over these assemblies' types, each assembly's on their own.</summary>
    public static RpcContractRegistry Sealed(params Type[][] assemblies)
    {
        var registry = new RpcContractRegistry(new FailOnErrorLogger());

        foreach (var types in assemblies)
        {
            registry.RegisterServerDirected(types);
            registry.RegisterBetweenClients(types);
        }

        registry.Seal(new RpcOffsetProvider());
        return registry;
    }

    // Shaped as the generators write manifests
    public static class EarlierMod
    {
        public static class ServerRpcManifest
        {
            public const string Id = "Earlier.Common";
            public const ushort TotalEventCount = 5;
            public const ushort TotalClientEventCount = 3;
        }
    }

    private static class HandwrittenEvent
    {
        public static class NetworkedEventManifest
        {
            public const string Id = "Handwritten.Common";
            public const ushort TotalEventCount = 1;
        }
    }
}
