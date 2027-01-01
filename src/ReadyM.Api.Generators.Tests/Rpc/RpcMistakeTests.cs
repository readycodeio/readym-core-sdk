using Xunit;

namespace ReadyM.Api.Generators.Tests.Rpc;

/// <summary>A mistake in a contract set or an RPC class, which nothing would be generated for or which would mean nothing, is the one error the build gives.</summary>
public sealed class RpcMistakeTests(ITestOutputHelper output)
{
    private const string Usings = """
        using ReadyM.SDK.Archetypes.Core;
        using ReadyM.SDK.Attributes;
        using ReadyM.SDK.Events;

        namespace Mod;

        """;

    [Theory]
    [InlineData("[RpcContracts] public static partial class K { [ClientToServer] public static void Ping(int a) { } }", "Ping")]
    [InlineData("[RpcContracts] public static partial class K { [ServerToClient] public static int Ping(int a) => a; }", "Ping")]
    [InlineData("[RpcContracts] public static partial class K { [ClientToClients(RelayMode.GlobalOthers)] public static partial bool Ping(int a); public static partial bool Ping(int a) => true; }", "Ping")]
    public void A_contract_method_that_is_no_partial_declaration(string contracts, string method)
        => Build(contracts).AssertOnlyError("SRPC011", $"RPC contract method '{method}' must be declared 'static partial void'");

    [Theory]
    [InlineData(ModSide.Server, "public class Hands { }")]
    [InlineData(ModSide.Client, "public class Hands { }")]
    [InlineData(ModSide.Server, "public abstract partial class Hands { }")]
    [InlineData(ModSide.Client, "public abstract partial class Hands { }")]
    public void An_rpc_class_nothing_is_generated_for(ModSide side, string declaration)
        => GeneratedMod.Build(output, $"{Usings}[RpcHandlersFor(typeof(Common.K))] {declaration}", side, references: Contracts())
            .AssertOnlyError("SRPC012", "'Hands' handles RPCs");

    [Theory]
    [InlineData(ModSide.Server)]
    [InlineData(ModSide.Client)]
    public void An_rpc_class_inside_another(ModSide side)
        => GeneratedMod.Build(output, $$"""
            {{Usings}}public partial class Outer { [RpcHandlersFor(typeof(Common.K))] public partial class Hands { } }
            """, side, references: Contracts())
            .AssertOnlyError("SRPC012", "'Hands' handles RPCs");

    private GeneratedMod Contracts()
        => GeneratedMod.Build(output, """
            using ReadyM.SDK.Attributes;
            namespace Common;
            [RpcContracts] public static partial class K { [ClientToServer] public static partial void Ping(int a); [ServerToClient] public static partial void Pong(int a); }
            """, name: "Common");

    private GeneratedMod Build(string source, ModSide side = ModSide.Common, string name = "Mod") => GeneratedMod.Build(output, Usings + source, side, name);
}
