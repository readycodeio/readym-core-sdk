using System.Runtime.Loader;
using ReadyM.Api.Multiplayer.Protocol.Enums;
using ReadyM.Api.Multiplayer.RPC;
using ReadyM.SDK.TestHarness;

namespace ReadyM.SDK.Tests.Rpc;

/// <summary>
/// The registry of every contract set the mods declare: built from their registrations, it hands out the codes by kind,
/// then ordinal Id, before anyone can hold it.
/// </summary>
public class RpcContractRegistryTests
{
    private static readonly ContractSet UpperB = new(RpcContractKind.ServerRpc, "B", "Ping");
    private static readonly ContractSet LowerB = new(RpcContractKind.ServerRpc, "b", "Ping", "Pong");
    private static readonly ContractSet Events = new(RpcContractKind.NetworkedEvent, "A", "Cheer");
    private static readonly ContractSet Peers = new(RpcContractKind.BetweenClientsRpc, "A", "Chat", "Wave");

    private readonly ErrorRecordingLogger _log = new();

    private RpcContractRegistry Registry(params IRpcContractRegistration[] registrations) => new(registrations, _log);

    [Fact]
    public void The_codes_go_by_kind_then_ordinal_Id_whatever_the_registration_order()
    {
        foreach (var registry in new[] { Registry(Peers, Events, LowerB, UpperB), Registry(UpperB, LowerB, Events, Peers) })
        {
            Assert.Equal(0, registry.GetOffset(RpcContractKind.ServerRpc, "B"));
            Assert.Equal(1, registry.GetOffset(RpcContractKind.ServerRpc, "b"));
            Assert.Equal(3, registry.GetOffset(RpcContractKind.NetworkedEvent, "A"));
            Assert.Equal(4, registry.GetOffset(RpcContractKind.BetweenClientsRpc, "A"));
            Assert.Equal(
                ["0 Ping (B)", "1 Ping (b)", "2 Pong (b)", "3 Cheer (A)"],
                registry.MessageNames.Select(message => $"{(ushort)(message.Code - RelayMessageCode.MinAnyCustomEvent)} {message.Name}"));
        }

        Assert.Empty(_log.Errors);
    }

    [Fact]
    public void Only_the_between_clients_codes_are_relayed_between_clients()
    {
        var registry = Registry(UpperB, LowerB, Events, Peers);

        Assert.Equal(
            [false, false, false, false, true, true, false],
            Enumerable.Range(0, 7).Select(index => registry.IsRelayedBetweenClients(RelayMessageCode.MinAnyCustomEvent + (ushort)index)));
        Assert.False(Registry().IsRelayedBetweenClients(RelayMessageCode.MinAnyCustomEvent));
    }

    [Theory]
    [InlineData("ServerRpc", "Missing")]
    [InlineData("NetworkedEvent", "B")]
    [InlineData("BetweenClientsRpc", "B")]
    public void Asking_for_a_set_nobody_registered_throws_naming_it(string kind, string id)
    {
        var thrown = Assert.Throws<InvalidOperationException>(() => Registry(UpperB).GetOffset(Enum.Parse<RpcContractKind>(kind), id));

        Assert.Contains($"{kind} set {id} ", thrown.Message);
    }

    [Fact]
    public void Registering_on_the_finished_registry_throws_and_changes_nothing()
    {
        var registry = Registry(UpperB, Events);

        AssertRefused(registry, new ContractSet(RpcContractKind.ServerRpc, "AAA", "First"), "ServerRpc set AAA");
        AssertRefused(registry, UpperB, "ServerRpc set B");
        AssertRefused(registry, new ContractSet(RpcContractKind.NetworkedEvent, "AAA", "First"), "NetworkedEvent set AAA");
        AssertRefused(registry, Peers, "BetweenClientsRpc set A");

        Assert.Equal((0, 1), (registry.GetOffset(RpcContractKind.ServerRpc, "B"), registry.GetOffset(RpcContractKind.NetworkedEvent, "A")));
        Assert.Throws<InvalidOperationException>(() => registry.GetOffset(RpcContractKind.ServerRpc, "AAA"));
        Assert.Equal(2, registry.MessageNames.Count);
    }

    [Fact]
    public void A_registration_that_keeps_the_registry_cannot_register_later()
    {
        var keeping = new KeepingRegistration();
        var registry = Registry(keeping, UpperB);
        Assert.Same(registry, keeping.Kept);

        AssertRefused(keeping.Kept!, LowerB, "ServerRpc set b");
    }

    private static void AssertRefused(IRpcContractRegistry registry, ContractSet set, string named)
    {
        var thrown = Assert.Throws<InvalidOperationException>(() => set.Register(registry));

        Assert.Contains("RpcContractRegistry finished construction", thrown.Message);
        Assert.Contains($"{named} cannot be registered any more", thrown.Message);
        Assert.Contains("Sets are registered by the registrations the registry is built from", thrown.Message);
    }

    [Fact]
    public void More_codes_than_the_space_holds_throws()
    {
        var half = Enumerable.Range(0, RpcContractRegistry.Capacity / 2 + 1).Select(index => $"M{index}").ToArray();

        var thrown = Assert.Throws<InvalidOperationException>(
            () => Registry(new ContractSet(RpcContractKind.ServerRpc, "Big", half), new ContractSet(RpcContractKind.BetweenClientsRpc, "Big", half)));

        Assert.Contains($"need {half.Length * 2} codes, and the custom code space holds {RpcContractRegistry.Capacity}", thrown.Message);
    }

    [Fact]
    public void As_many_codes_as_the_space_holds_fit()
    {
        var all = Enumerable.Range(0, RpcContractRegistry.Capacity).Select(index => $"M{index}").ToArray();

        Assert.Equal(ushort.MaxValue - 1, (int)Registry(new ContractSet(RpcContractKind.ServerRpc, "Big", all)).MessageNames[^1].Code);
    }

    [Fact]
    public void A_set_loaded_into_two_load_contexts_is_one_set_with_one_slice()
    {
        var reloaded = new AssemblyLoadContext(nameof(RpcContractRegistryTests), isCollectible: true);
        var original = typeof(ExternalMod.ServerRpcManifest).Assembly;
        var copy = reloaded.LoadFromAssemblyPath(original.Location);
        Assert.NotSame(original, copy);

        var single = Registry(TestContracts.GeneratedBy(original));
        var both = Registry([.. TestContracts.GeneratedBy(original), .. TestContracts.GeneratedBy(copy)]);

        Assert.Equal(single.MessageNames, both.MessageNames);
        foreach (var kind in new[] { RpcContractKind.ServerRpc, RpcContractKind.NetworkedEvent, RpcContractKind.BetweenClientsRpc })
            Assert.Equal(single.GetOffset(kind, ExternalMod.ServerRpcManifest.Id), both.GetOffset(kind, ExternalMod.ServerRpcManifest.Id));
        Assert.Empty(_log.Errors);
        reloaded.Unload();
    }

    /// <summary>As many messages, so only their names tell the copies apart.</summary>
    [Fact]
    public void Two_different_copies_of_a_set_are_an_error_and_the_first_counts()
    {
        var registry = Registry(LowerB, new ContractSet(RpcContractKind.ServerRpc, "b", "Pong", "Zap"), Events);

        Assert.Contains("ServerRpc set b is loaded twice with different messages, Ping, Pong and Pong, Zap", Assert.Single(_log.Errors));
        Assert.Equal(["Ping (b)", "Pong (b)", "Cheer (A)"], registry.MessageNames.Select(message => message.Name));
    }

    /// <summary>The generated registrations against the constants generated code sends with: each name is at its constant's place.</summary>
    [Fact]
    public void The_generated_registrations_number_the_messages_as_the_manifests_do()
    {
        var registry = Registry(TestContracts.ExternalMod);
        var rpcs = registry.GetOffset(RpcContractKind.ServerRpc, ExternalMod.ServerRpcManifest.Id);
        var events = registry.GetOffset(RpcContractKind.NetworkedEvent, ExternalMod.NetworkedEventManifest.Id);

        Assert.NotEmpty(registry.MessageNames);
        Assert.All(registry.MessageNames, message =>
        {
            var constant = $"{message.Name[..message.Name.IndexOf(' ')]}Code";
            var expected = typeof(ExternalMod.ServerRpcManifest).GetField(constant) is { } rpc
                ? (RelayMessageCode)rpc.GetValue(null)! + rpcs
                : (RelayMessageCode)typeof(ExternalMod.NetworkedEventManifest).GetField(constant)!.GetValue(null)! + events;
            Assert.Equal(expected, message.Code);
        });
    }

    private sealed class KeepingRegistration : IRpcContractRegistration
    {
        public IRpcContractRegistry? Kept { get; private set; }

        public void Register(IRpcContractRegistry registry) => Kept = registry;
    }
}
