using System.Reflection;
using Microsoft.CodeAnalysis;
using ReadyM.Api.Generators;
using Xunit;

namespace ReadyM.Api.Generators.Tests.Rpc;

/// <summary>
/// The third RPC direction: one client sends, the relay decides which other clients hear it, and
/// every one of them runs the same handler. Contracts are declared beside the other two directions,
/// so the split that matters is the code space, which is the client one rather than the server one.
/// </summary>
public class ClientToClientsTests(ITestOutputHelper output)
{
    private static readonly Assembly[] Sdk = [typeof(SDK.Attributes.ClientToClientsAttribute).Assembly];

    /// <summary>
    /// What a client mod cannot reach, which is how the generators tell the two sides apart. The
    /// test assembly references it, so a client project has to be described by what it leaves out.
    /// </summary>
    private static readonly string[] AsAClientMod =
    [
        typeof(ReadyM.Relay.Server.Sdk.Rpc.ServerRpcHandlersBase).Assembly.GetName().Name!,
    ];

    private const string Contracts = """
        using ReadyM.Api.Multiplayer;
        using ReadyM.SDK.Attributes;

        namespace Mod.Common;

        [RpcContracts]
        public static partial class Contracts
        {
            [ClientToServer] public static partial void ScaleBossHp(int percent);
            [ServerToClient] public static partial void BossHpScaled(int percent);
            [ClientToClients(RelayMode.GlobalOthers)] public static partial void ChatMessage(string text);
        }
        """;

    private const string Client = """
        using ReadyM.Api.Multiplayer;
        using ReadyM.SDK.Attributes;
        using Mod.Common;

        namespace Mod;

        [RpcHandlersFor(typeof(Contracts))]
        public partial class ModRpc
        {
        }
        """;

    // -- the manifest ------------------------------------------------------------------------------

    /// <summary>A peer-to-peer name is numbered within its own block, which the host places after every server code.</summary>
    [Fact]
    public void A_peer_to_peer_name_is_numbered_within_its_own_block()
    {
        var manifest = Manifest();

        Assert.Contains(
            "public const RelayMessageCode ChatMessageCode =\r\n"
                .Replace("\r\n", Environment.NewLine)
            + "        (RelayMessageCode)(RelayMessageCode.MinAnyCustomEvent + 0);",
            manifest);
    }

    [Fact]
    public void The_server_names_are_in_the_manifest_too()
    {
        var manifest = Manifest();

        Assert.Contains("BossHpScaledCode", manifest);
        Assert.Contains("ScaleBossHpCode", manifest);
    }

    /// <summary>The server's names and the peer-to-peer ones are separate sets, each registered with its names in code order.</summary>
    [Fact]
    public void Each_block_is_registered_with_its_own_names()
    {
        var registration = Generated(ContractsRun(), "GeneratedRpcContractRegistration");

        Assert.Contains("registry.RegisterServerRpcs(global::Mod.Common.ServerRpcManifest.Id, \"BossHpScaled\", \"ScaleBossHp\");", registration);
        Assert.Contains("registry.RegisterBetweenClientsRpcs(global::Mod.Common.ServerRpcManifest.Id, \"ChatMessage\");", registration);
        Assert.Contains(
            "services.RegisterSingleton<global::ReadyM.Api.Multiplayer.RPC.IRpcContractRegistration, GeneratedRpcContractRegistration>();",
            registration);
    }

    // -- the client class --------------------------------------------------------------------------

    /// <summary>Both ends of a peer-to-peer RPC are the same class, since every client runs it.</summary>
    [Fact]
    public void A_peer_to_peer_rpc_gets_a_sender_and_a_handler_on_the_client()
    {
        var generated = ClientCode();

        Assert.Contains("public void SendChatMessage(string text)", generated);
        Assert.Contains("partial void OnChatMessage(global::ReadyM.Api.Idents.PlayerId sender, string text);", generated);
    }

    /// <summary>It is relayed rather than routed, and the mode the contract named is what the relay is told.</summary>
    [Fact]
    public void It_is_sent_by_relay_mode_out_of_the_client_offset()
    {
        var generated = ClientCode();

        Assert.Contains("RelayMessage.ByRelayMode(", generated);
        Assert.Contains("(byte)2", generated);
        Assert.Contains("ServerRpcManifest.ChatMessageCode + BetweenClientsRpcOffset", generated);
    }

    /// <summary>The local player is the sender the message carries, so there is nothing to send without one.</summary>
    [Fact]
    public void It_sends_nothing_before_this_client_has_a_player_id()
        => Assert.Contains("if (!RelayClient.PlayerId.HasValue)", ClientCode());

    /// <summary>The receiver is told who sent it, which is the one thing it cannot work out for itself.</summary>
    [Fact]
    public void The_handler_is_handed_the_player_it_came_from()
    {
        var generated = ClientCode();

        Assert.Contains("var sender = __header.Sender;", generated);
        var sender = generated.IndexOf("var sender = __header.Sender;", StringComparison.Ordinal);
        var gameThread = generated.IndexOf("RunOnGameThread(() =>", sender, StringComparison.Ordinal);
        var read = generated.IndexOf("__ok &= __reader.TryReadString(out text);", sender, StringComparison.Ordinal);
        var handler = generated.IndexOf("OnChatMessage(sender, text);", sender, StringComparison.Ordinal);
        Assert.True(gameThread >= 0 && read > gameThread && handler > read, "the text is read on the game thread, before the handler");
    }

    /// <summary>A separate dispatcher, because the two spaces arrive through different relay callbacks.</summary>
    [Fact]
    public void It_is_dispatched_and_registered_through_the_client_rpc_handlers()
    {
        var generated = ClientCode();

        Assert.Contains("private void OnClientEvent(CustomRelayEventHeader __header, NetDataReader __reader)", generated);
        Assert.Contains("RelayClient.AddClientRpcMessageHandler(", generated);
        Assert.Contains("RelayClient.RemoveClientRpcMessageHandler(", generated);
    }

    /// <summary>
    /// Handler classes are usually sealed, and a protected member of a sealed class is a warning (CS0628)
    /// in every mod that has one. Only the class itself hands its dispatchers to the relay.
    /// </summary>
    [Fact]
    public void A_sealed_handler_class_gets_no_warning_about_its_dispatchers()
    {
        var result = SourceGeneratorTestHelper.RunGenerators(
            [("Client.cs", Client.Replace("\npartial class ModRpc", "public sealed partial class ModRpc"))],
            [new ServerRpcEventGenerator()],
            output,
            Sdk,
            alsoReferenceMetadata: [ContractsRun().OutputCompilation.ToMetadataReference()],
            withoutReferences: AsAClientMod);

        Assert.DoesNotContain(result.OutputDiagnostics, d => d.Id == "CS0628");
        Assert.DoesNotContain(result.OutputDiagnostics, d => d.Severity == DiagnosticSeverity.Error);
    }

    /// <summary>The other two directions are untouched by it, and still go through the server's own offset.</summary>
    [Fact]
    public void The_server_directions_are_unchanged()
    {
        var generated = ClientCode();

        Assert.Contains("public void SendScaleBossHp(int percent)", generated);
        Assert.Contains("partial void OnBossHpScaled(int percent);", generated);
        Assert.Contains("RelayClient.AddServerRpcMessageHandler(", generated);
    }

    /// <summary>The class only names its contracts, so the base it needs is written for it.</summary>
    [Fact]
    public void A_class_without_a_base_of_its_own_is_given_one()
        => Assert.Contains(
            "\npartial class ModRpc : global::ReadyM.Api.Multiplayer.RPC.RpcBase",
            ClientCode());

    /// <summary>And one that writes the client base itself keeps it, or the two halves would disagree.</summary>
    [Fact]
    public void A_class_that_names_its_own_base_is_left_with_it()
    {
        var generated = ClientCode("""
            using ReadyM.Api.Multiplayer;
            using ReadyM.SDK.Attributes;
            using ReadyM.Api.Multiplayer.RPC;
            using Mod.Common;

            namespace Mod;

            [RpcHandlersFor(typeof(Contracts))]
            public partial class ModRpc : RpcBase
            {
            }
            """);

        Assert.Contains("\npartial class ModRpc", generated);
        Assert.DoesNotContain("ModRpc :", generated);
    }

    // -- what it refuses ---------------------------------------------------------------------------

    /// <summary>
    /// Overloads of a name share one wire code, and the two spaces number theirs separately, so a
    /// name has to sit in one of them.
    /// </summary>
    [Fact]
    public void A_name_that_mixes_the_two_spaces_is_refused()
        => Assert.Contains(
            Reported("""
                using ReadyM.Api.Multiplayer;
                using ReadyM.SDK.Attributes;

                namespace Mod.Common;

                [RpcContracts]
                public static partial class Contracts
                {
                    [ClientToServer]
                    [ClientToClients(RelayMode.GlobalOthers)]
                    public static partial void Muddle(int value);
                }
                """),
            diagnostic => diagnostic.Id == "SRPC006");

    /// <summary>Saying nothing at all is still refused, and the message now offers all three.</summary>
    [Fact]
    public void A_contract_method_with_no_direction_is_still_refused()
        => Assert.Contains(
            Reported("""
                using ReadyM.Api.Multiplayer;
                using ReadyM.SDK.Attributes;

                namespace Mod.Common;

                [RpcContracts]
                public static partial class Contracts
                {
                    public static partial void Silent(int value);
                }
                """),
            diagnostic => diagnostic.Id == "SRPC001");

    private string Manifest() => Generated(ContractsRun(), "ServerRpcManifest");

    private string ClientCode(string client = Client)
    {
        var result = SourceGeneratorTestHelper.RunGenerators(
            [("Client.cs", client)],
            [new ServerRpcEventGenerator()],
            output,
            Sdk,
            alsoReferenceMetadata: [ContractsRun().OutputCompilation.ToMetadataReference()],
            withoutReferences: AsAClientMod);

        return Generated(result, "RpcEvents");
    }

    private SourceGeneratorTestHelper.GeneratorRunResult ContractsRun() =>
        SourceGeneratorTestHelper.RunGenerators(
            [("Contracts.cs", Contracts)], [new ServerRpcContractGenerator()], output, Sdk,
            assemblyName: "Mod.Common");

    private Diagnostic[] Reported(string contracts) =>
        [.. SourceGeneratorTestHelper.RunGenerators(
            [("Contracts.cs", contracts)], [new ServerRpcContractGenerator()], output, Sdk)
            .CompilationDiagnostics];

    private static string Generated(SourceGeneratorTestHelper.GeneratorRunResult result, string hint)
        => string.Concat(result.GeneratedSyntaxTrees
            .Where(tree => tree.FilePath.Contains(hint, StringComparison.Ordinal))
            .Select(tree => tree.ToString()));
}
