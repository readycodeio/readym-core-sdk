using System.Runtime.Loader;
using ReadyM.Api.Multiplayer.Protocol.Enums;
using ReadyM.Api.Multiplayer.RPC;
using ReadyM.SDK.TestHarness;

namespace ReadyM.SDK.Tests.Rpc;

/// <summary>
/// The registry of every contract set a host loaded: the host registers them, Seal hands out the codes by kind, then
/// ordinal Id, and only then can anything ask for a set's offset.
/// </summary>
public class RpcContractRegistryTests
{
    private readonly ErrorRecordingLogger _log = new();

    [Fact]
    public void Seal_hands_out_the_codes_by_kind_then_ordinal_Id_whatever_the_registration_order()
    {
        var registry = Server(typeof(EventsA.NetworkedEventManifest), typeof(RpcsLowerB.ServerRpcManifest), typeof(RpcsUpperB.ServerRpcManifest));

        registry.Seal(new RpcOffsetProvider());

        Assert.Equal(0, registry.GetOffset(RpcContractKind.ServerRpc, "B"));
        Assert.Equal(1, registry.GetOffset(RpcContractKind.ServerRpc, "b"));
        Assert.Equal(3, registry.GetOffset(RpcContractKind.NetworkedEvent, "A"));
        Assert.Equal(
            ["0 Ping (B)", "1 Ping (b)", "2 Pong (b)", "3 Cheer (A)"],
            registry.ReadMessageNames().Select(message => $"{(ushort)(message.Code - RelayMessageCode.MinAnyCustomEvent)} {message.Name}"));
        Assert.Empty(_log.Errors);
    }

    /// <summary>The between-clients codes, which only the client has, come after everything the server numbers.</summary>
    [Fact]
    public void A_client_and_a_server_give_the_same_sets_the_same_codes()
    {
        var server = Server(typeof(RpcsUpperB.ServerRpcManifest), typeof(RpcsLowerB.ServerRpcManifest), typeof(EventsA.NetworkedEventManifest));
        var client = Client(typeof(EventsA.NetworkedEventManifest), typeof(RpcsLowerB.ServerRpcManifest), typeof(RpcsUpperB.ServerRpcManifest));
        var clientCodes = new RpcOffsetProvider();

        server.Seal(new RpcOffsetProvider());
        client.Seal(clientCodes);

        foreach (var (kind, id) in new[] { (RpcContractKind.ServerRpc, "B"), (RpcContractKind.ServerRpc, "b"), (RpcContractKind.NetworkedEvent, "A") })
            Assert.Equal(server.GetOffset(kind, id), client.GetOffset(kind, id));

        Assert.Equal(4, client.GetOffset(RpcContractKind.BetweenClientsRpc, "B"));
        Assert.Equal(6, client.GetOffset(RpcContractKind.BetweenClientsRpc, "b"));
        Assert.Equal(
            [false, false, false, false, true, true, false],
            Enumerable.Range(0, 7).Select(index => clientCodes.IsRelayedBetweenClients(RelayMessageCode.MinAnyCustomEvent + (ushort)index)));
        Assert.Empty(_log.Errors);
    }

    [Fact]
    public void Check_names_a_set_declared_twice_and_a_total_over_the_code_space_together()
    {
        var registry = Server(
            typeof(RpcsUpperB.ServerRpcManifest), typeof(RpcsUpperB.ServerRpcManifest), typeof(BigRpcs.ServerRpcManifest),
            typeof(BigEvents.NetworkedEventManifest));

        var problems = new List<string>();
        registry.Check(problems);

        Assert.Equal(2, problems.Count);
        Assert.Contains("ServerRpc set B is declared twice", problems[0]);
        Assert.Contains(typeof(RpcsUpperB).Assembly.Location, problems[0]);
        Assert.Contains($"holds {RpcOffsetProvider.Capacity}", problems[1]);
        Assert.Empty(_log.Errors);
    }

    [Fact]
    public void Asking_before_Seal_throws_naming_the_set()
    {
        var registry = Server(typeof(RpcsUpperB.ServerRpcManifest));

        var thrown = Assert.Throws<InvalidOperationException>(() => registry.GetOffset(RpcContractKind.ServerRpc, "B"));

        Assert.Contains("ServerRpc set B ", thrown.Message);
        Assert.Contains("not sealed", thrown.Message);
        Assert.Throws<InvalidOperationException>(() => registry.ReadMessageNames());
    }

    [Fact]
    public void Asking_for_a_set_nobody_registered_throws_naming_it()
    {
        var registry = Server(typeof(RpcsUpperB.ServerRpcManifest));
        registry.Seal(new RpcOffsetProvider());

        foreach (var (kind, id) in new[] { (RpcContractKind.ServerRpc, "Missing"), (RpcContractKind.NetworkedEvent, "B"), (RpcContractKind.BetweenClientsRpc, "B") })
        {
            var thrown = Assert.Throws<InvalidOperationException>(() => registry.GetOffset(kind, id));
            Assert.Contains($"{kind} set {id} ", thrown.Message);
        }
    }

    [Fact]
    public void Nothing_registers_after_Seal_and_it_seals_once()
    {
        var registry = Server();
        registry.Seal(new RpcOffsetProvider());

        Assert.Throws<InvalidOperationException>(() => registry.RegisterServerDirected([typeof(RpcsUpperB.ServerRpcManifest)]));
        Assert.Throws<InvalidOperationException>(() => registry.Seal(new RpcOffsetProvider()));
    }

    [Fact]
    public void A_set_loaded_into_two_load_contexts_is_one_set_with_one_slice()
    {
        var reloaded = new AssemblyLoadContext(nameof(RpcContractRegistryTests), isCollectible: true);
        var copy = reloaded.LoadFromAssemblyPath(typeof(ExternalMod.ServerRpcManifest).Assembly.Location).GetTypes();
        Assert.DoesNotContain(typeof(ExternalMod.ServerRpcManifest), copy);
        var (once, twice) = (new RpcOffsetProvider(), new RpcOffsetProvider());

        var single = new RpcContractRegistry(_log);
        single.RegisterServerDirected(TestContracts.ExternalModTypes);
        single.Seal(once);
        var both = new RpcContractRegistry(_log);
        both.RegisterServerDirected(TestContracts.ExternalModTypes);
        both.RegisterServerDirected(copy);
        both.Seal(twice);

        Assert.Equal(once.CurrentOffset, twice.CurrentOffset);
        Assert.Equal(
            single.GetOffset(RpcContractKind.NetworkedEvent, ExternalMod.NetworkedEventManifest.Id),
            both.GetOffset(RpcContractKind.NetworkedEvent, ExternalMod.NetworkedEventManifest.Id));
        Assert.Empty(_log.Errors);
        reloaded.Unload();
    }

    [Fact]
    public void Two_sizes_for_one_Id_are_an_error()
    {
        var registry = Client(typeof(RpcsUpperB.ServerRpcManifest), typeof(RebuiltRpcsUpperB.ServerRpcManifest));

        registry.Seal(new RpcOffsetProvider());

        Assert.Contains("Contract set B is loaded in two sizes, 1 codes and 2", Assert.Single(_log.Errors));
    }

    [Fact]
    public void A_manifest_without_its_members_is_an_error_naming_the_assembly()
    {
        Server(typeof(Incomplete.ServerRpcManifest));

        Assert.Contains(typeof(Incomplete).Assembly.GetName().Name!, Assert.Single(_log.Errors));
    }

    /// <summary>A server's registry over these manifests, each its own assembly's.</summary>
    private RpcContractRegistry Server(params Type[] manifests)
    {
        var registry = new RpcContractRegistry(_log);
        foreach (var manifest in manifests)
            registry.RegisterServerDirected([manifest]);

        return registry;
    }

    private RpcContractRegistry Client(params Type[] manifests)
    {
        var registry = Server(manifests);
        foreach (var manifest in manifests)
            registry.RegisterBetweenClients([manifest]);

        return registry;
    }

    // Shaped as the generators write manifests

    private static class RpcsUpperB
    {
        public static class ServerRpcManifest
        {
            public const string Id = "B";
            public const ushort TotalEventCount = 1;
            public const ushort TotalClientEventCount = 2;
            public const RelayMessageCode PingCode = RelayMessageCode.MinAnyCustomEvent + 0;
        }
    }

    private static class RebuiltRpcsUpperB
    {
        public static class ServerRpcManifest
        {
            public const string Id = "B";
            public const ushort TotalEventCount = 2;
            public const ushort TotalClientEventCount = 2;
        }
    }

    private static class RpcsLowerB
    {
        public static class ServerRpcManifest
        {
            public const string Id = "b";
            public const ushort TotalEventCount = 2;
            public const ushort TotalClientEventCount = 0;
            public const RelayMessageCode PingCode = RelayMessageCode.MinAnyCustomEvent + 0;
            public const RelayMessageCode PongCode = RelayMessageCode.MinAnyCustomEvent + 1;
        }
    }

    private static class EventsA
    {
        public static class NetworkedEventManifest
        {
            public const string Id = "A";
            public const ushort TotalEventCount = 1;
            public const RelayMessageCode CheerCode = RelayMessageCode.MinAnyCustomEvent + 0;
        }
    }

    private static class BigRpcs
    {
        public static class ServerRpcManifest
        {
            public const string Id = "Big";
            public const ushort TotalEventCount = 40000;
        }
    }

    private static class BigEvents
    {
        public static class NetworkedEventManifest
        {
            public const string Id = "Big";
            public const ushort TotalEventCount = 40000;
        }
    }

    private static class Incomplete
    {
        public static class ServerRpcManifest
        {
            public const string Id = "Incomplete";
        }
    }
}
