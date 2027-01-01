using Xunit;

namespace ReadyM.Api.Generators.Tests.Rpc;

/// <summary>
/// The RPC classes of a mod, run on each side: what is sent, what its handlers are called with, and that every handler that was added is
/// removed again.
/// </summary>
public sealed class RpcRunTests(ITestOutputHelper output)
{
    private const string Contracts = """
        using ReadyM.Api.Multiplayer;
        using ReadyM.SDK.Attributes;
        namespace Common;
        [RpcContracts]
        public static partial class K
        {
            [ClientToServer] public static partial void Ask(int a, string b, long c);
            [ClientToServer, ServerToClient] public static partial void Ping(int a, int b);
            [ServerToClient] public static partial void Tell(int a, string b);
            [ClientToClients(RelayMode.GlobalOthers)] public static partial void Wave(int a, string b);
        }
        """;

    private const string Usings = """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using Common;
        using Friflo.Engine.ECS;
        using LiteNetLib.Utils;
        using Microsoft.Extensions.Logging;
        using ReadyM.Api.Helpers;
        using ReadyM.Api.Idents;
        using ReadyM.Api.Multiplayer;
        using ReadyM.Api.Multiplayer.Extensions;
        using ReadyM.Api.Multiplayer.Protocol.Enums;
        using ReadyM.Api.Serialization;
        using ReadyM.Relay.Server.Sdk.Rpc;
        using ReadyM.SDK.Attributes;
        using ReadyM.SDK.TestHarness;

        namespace Mod;

        """;

    [Fact]
    public void A_server_sends_receives_and_lets_go_of_every_handler()
        => Assert.Equal(
        [
            "to 5: Tell 7 seven, 0 left",
            "to 5: Ping 8 9, 0 left",
            "Ask 1 two 3 from 4 in Dimension[6]",
            "Ping 10 11 from 4 in Dimension[6]",
            "Error: RPC handler Hands.OnPing of mod 'ReadyM.SDK.Tests' threw for Ping from player PlayerId[4], this message is skipped",
            "Ask is gone: True",
            "Ping is gone: True",
        ], Run(ModSide.Server, """
            [RpcHandlersFor(typeof(K))]
            public sealed partial class Hands
            {
                public readonly List<string> Said = new();
                partial void OnAsk(RpcContext context, int a, string b, long c) => Said.Add($"Ask {a} {b} {c} from {context.Sender.RawValue} in {context.Dimension}");
                partial void OnPing(RpcContext context, int a, int b)
                {
                    Said.Add($"Ping {a} {b} from {context.Sender.RawValue} in {context.Dimension}");
                    throw new InvalidOperationException("broken");
                }
            }

            public static class Test
            {
                public static string[] Run()
                {
                    (ServerRpcManifest.Offset, ServerRpcManifest.ClientOffset) = (10, 20);
                    var hands = new Hands();
                    var relay = new FakeRpcRelay();
                    using var rpc = relay.CreateRpcApi();
                    hands.LateBind(rpc, null!, null!, null!, new Said(hands.Said));
                    hands.OnScopeStart();

                    hands.SendTell(new PlayerId(5), 7, "seven");
                    hands.SendPing(new PlayerId(5), 8, 9);
                    foreach (var (player, message) in relay.Sent)
                    {
                        var reader = new NetDataReader(message);
                        var code = (RelayMessageCode)reader.GetVarUShort();
                        hands.Said.Add($"to {player.RawValue}: " + (code == ServerRpcManifest.TellCode + 10 ? $"Tell {reader.GetInt()} {reader.GetString()}"
                            : code == ServerRpcManifest.PingCode + 10 ? $"Ping {reader.GetInt()} {reader.GetInt()}" : "?") + $", {reader.AvailableBytes} left");
                    }

                    var body = new NetDataWriter();
                    body.Put(1); body.Put("two"); body.Put(3L);
                    relay.Deliver(ServerRpcManifest.AskCode + 10, new PlayerId(4), body, new DimensionId(6));
                    body.Reset();
                    body.Put(10); body.Put(11);
                    relay.Deliver(ServerRpcManifest.PingCode + 10, new PlayerId(4), body, new DimensionId(6));

                    hands.Dispose();
                    foreach (var (name, code) in new[] { ("Ask", ServerRpcManifest.AskCode), ("Ping", ServerRpcManifest.PingCode) })
                    {
                        var gone = false;
                        try { relay.Deliver(code + 10, new PlayerId(4), body, new DimensionId(6)); } catch (KeyNotFoundException) { gone = true; }
                        hands.Said.Add($"{name} is gone: {gone}");
                    }

                    return hands.Said.ToArray();
                }
            }
            """));

    [Fact]
    public void A_client_sends_receives_and_lets_go_of_every_handler()
        => Assert.Equal(
        [
            "3 sent, the last by GlobalOthers",
            "sent Ask 1 two 3, 0 left",
            "sent Ping 4 5, 0 left",
            "the game's next frame",
            "Tell 6 six",
            "Ping 7 8",
            "Wave 9 nine from 1",
            "handlers left: 0",
            "Wave is gone",
        ], Run(ModSide.Client, """
            [RpcHandlersFor(typeof(K))]
            public sealed partial class Hands
            {
                public readonly List<string> Said = new();
                partial void OnTell(int a, string b) => Said.Add($"Tell {a} {b}");
                partial void OnPing(int a, int b) => Said.Add($"Ping {a} {b}");
                partial void OnWave(PlayerId sender, int a, string b) => Said.Add($"Wave {a} {b} from {sender.RawValue}");
            }

            public static class Test
            {
                public static string[] Run()
                {
                    (ServerRpcManifest.Offset, ServerRpcManifest.ClientOffset) = (10, 20);
                    var hands = new Hands();
                    var client = new FakeRpcClient();
                    var game = new PendingActionUpdater<CommandBufferSynced>(null!, new Said(hands.Said));
                    hands.LateBind(client, null!, null!, null!, new Said(hands.Said), game);
                    hands.OnScopeStart();

                    hands.SendAsk(1, "two", 3);
                    hands.SendPing(4, 5);
                    hands.SendWave(9, "nine");
                    client.PlayerId = null;
                    hands.SendWave(0, "nobody yet");
                    hands.Said.Add($"{client.Sent} sent, the last by {client.Messages[2].Mode}");
                    var sent = client.Messages.Select(message => new NetDataReader(message.Writer.CopyData())).ToList();
                    sent[0].GetVarUShort();
                    hands.Said.Add($"sent Ask {sent[0].GetInt()} {sent[0].GetString()} {sent[0].GetLong()}, {sent[0].AvailableBytes} left");
                    sent[1].GetVarUShort();
                    hands.Said.Add($"sent Ping {sent[1].GetInt()} {sent[1].GetInt()}, {sent[1].AvailableBytes} left");

                    var body = new NetDataWriter();
                    body.Put(6); body.Put("six");
                    client.Deliver(ServerRpcManifest.TellCode + 10, body);
                    body = new NetDataWriter();
                    body.Put(7); body.Put(8);
                    client.Deliver(ServerRpcManifest.PingCode + 10, body);
                    client.DeliverRelayed(sent[2]);
                    hands.Said.Add("the game's next frame");
                    game.SetThread(System.Threading.Thread.CurrentThread);
                    game.Update();

                    hands.Dispose();
                    hands.Said.Add($"handlers left: {client.Subscriptions}");
                    try { client.DeliverRelayed(new NetDataReader(client.Messages[2].Writer.CopyData())); } catch (KeyNotFoundException) { hands.Said.Add("Wave is gone"); }
                    return hands.Said.ToArray();
                }
            }
            """));

    [Theory]
    [InlineData("[ClientToServer] public static partial void Ping(int a); [ClientToServer] public static partial void Ping(long a);", "[ClientToServer]")]
    [InlineData("[ServerToClient] public static partial void Ping(int a); [ServerToClient] public static partial void Ping(long a);", "[ServerToClient]")]
    public void A_direction_twice_is_an_error_at_each(string methods, string direction)
        => GeneratedMod.Build(output, $"using ReadyM.SDK.Attributes; namespace Common; [RpcContracts] public static partial class K {{ {methods} }}")
            .AssertOnlyErrors("SRPC002", $"RPC name 'Ping' declares the {direction} direction more than once", $"RPC name 'Ping' declares the {direction} direction more than once");

    /// <summary>The manifest is generated beside the contracts, so a class in the contracts' own project does not find it yet.</summary>
    [Theory]
    [InlineData(ModSide.Server)]
    [InlineData(ModSide.Client)]
    public void Contracts_without_a_manifest_are_an_error(ModSide side)
        => GeneratedMod.Build(output, """
            using ReadyM.SDK.Attributes;
            namespace Mod;
            [RpcContracts] public static partial class K { [ClientToServer] public static partial void Ping(int a); }
            [RpcHandlersFor(typeof(K))] public partial class Hands;
            """, side).AssertOnlyError("SRPC003", "No ServerRpcManifest was found in 'Mod'");

    [Theory]
    [InlineData(ModSide.Server)]
    [InlineData(ModSide.Client)]
    public void A_type_that_is_no_contract_set_is_an_error(ModSide side)
        => GeneratedMod.Build(output, """
            using ReadyM.SDK.Attributes;
            namespace Mod;
            public static class NotContracts;
            [RpcHandlersFor(typeof(NotContracts))] public partial class Hands;
            """, side).AssertOnlyError("SRPC005", "'Mod.NotContracts' is not annotated with [RpcContracts]");

    private string[] Run(ModSide side, string source)
        => GeneratedMod.Build(output, [("Hands.cs", Usings + source), ("World.cs", FakeWorld.Source)], side, GeneratedMod.SdkInternals,
            GeneratedMod.Build(output, Contracts, name: "Common")).RunTest();
}
