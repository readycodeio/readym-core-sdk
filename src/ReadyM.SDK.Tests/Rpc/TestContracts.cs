using System.Reflection;
using ReadyM.Api.DI;
using ReadyM.Api.Multiplayer.Protocol.Enums;
using ReadyM.Api.Multiplayer.RPC;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.TestHarness;
using ReadyM.SDK.Tests.ExternalMod;

namespace ReadyM.SDK.Tests.Rpc;

/// <summary>Contract registries, for tests that build a host's handlers and coordinators by hand.</summary>
internal static class TestContracts
{
    /// <summary>The set of the one event a test declares by hand. Alone in its registry, its codes are not moved.</summary>
    public const string HandwrittenSet = "Handwritten.Common";

    /// <summary>Another mod's sets, numbered before the external mod's.</summary>
    public static IRpcContractRegistration EarlierMod => new EarlierModRegistration();

    public static IRpcContractRegistration[] ExternalMod => GeneratedBy(typeof(ServerRpcManifest).Assembly);

    public static RpcContractRegistry OfHandwrittenEvent() => Of([new ContractSet(RpcContractKind.NetworkedEvent, HandwrittenSet, "Event")]);

    /// <summary>The external mod's sets, behind another mod's, so that none of their offsets is 0.</summary>
    public static RpcContractRegistry OfExternalMod() => Of([EarlierMod, .. ExternalMod]);

    public static RpcContractRegistry Of(params IRpcContractRegistration[] registrations) => new(registrations, new FailOnErrorLogger());

    public static RelayMessageCode ExternalModRpc(RelayMessageCode codeInSet)
        => codeInSet + OfExternalMod().GetOffset(RpcContractKind.ServerRpc, ServerRpcManifest.Id);

    public static RelayMessageCode ExternalModEvent(RelayMessageCode codeInSet)
        => codeInSet + OfExternalMod().GetOffset(RpcContractKind.NetworkedEvent, NetworkedEventManifest.Id);

    /// <summary>What a scan of the assembly puts in the container for the registry.</summary>
    public static IRpcContractRegistration[] GeneratedBy(Assembly assembly)
    {
        using var container = new Container();
        container.Init();
        Assert.True(GeneratedShapes.RegisterRpcContractsFixMe(container, assembly));

        return [.. container.ResolveAll<IRpcContractRegistration>()];
    }

    private sealed class EarlierModRegistration : IRpcContractRegistration
    {
        public void Register(IRpcContractRegistry registry)
        {
            registry.RegisterServerRpcs("Earlier.Common", "A", "B", "C", "D", "E");
            registry.RegisterBetweenClientsRpcs("Earlier.Common", "F", "G", "H");
        }
    }

    private sealed class Container : DependencyContainerBase;
}

/// <summary>A contract set a test declares by hand.</summary>
internal sealed class ContractSet(RpcContractKind kind, string id, params string[] codeNames) : IRpcContractRegistration
{
    public void Register(IRpcContractRegistry registry)
    {
        switch (kind)
        {
            case RpcContractKind.ServerRpc: registry.RegisterServerRpcs(id, codeNames); break;
            case RpcContractKind.NetworkedEvent: registry.RegisterNetworkedEvents(id, codeNames); break;
            case RpcContractKind.BetweenClientsRpc: registry.RegisterBetweenClientsRpcs(id, codeNames); break;
            default: throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unhandled RPC contract kind.");
        }
    }
}
