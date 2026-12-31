using System.Reflection;
using Microsoft.CodeAnalysis;
using ReadyM.Api.Generators;
using Xunit;

namespace ReadyM.Api.Generators.Tests.Rpc;

/// <summary>A contract method declares an RPC and sends nothing, so a call to one does not build.</summary>
public class ContractCallTests(ITestOutputHelper output)
{
    private static readonly Assembly[] Sdk = [typeof(ReadyM.SDK.Attributes.RpcContractsAttribute).Assembly];

    private const string Contracts = """
        using ReadyM.Api.Multiplayer;
        using ReadyM.SDK.Attributes;

        namespace Mod.Common;

        [RpcContracts]
        public static partial class BellRpcContracts
        {
            [ClientToServer] public static partial void Ring(int times);

            [System.Obsolete("Ring instead")]
            [ClientToServer] public static partial void Clang(int times);
        }
        """;

    [Fact]
    public void Calling_a_contract_method_is_an_error_that_says_what_to_call()
    {
        var error = Assert.Single(Errors("public static void Use() => BellRpcContracts.Ring(3);"));

        Assert.Equal("CS0619", error.Id);
        Assert.Contains(
            "This only declares the RPC. Call SendRing on the class with [RpcHandlersFor(typeof(BellRpcContracts))].", error.GetMessage());
    }

    [Fact]
    public void Naming_a_contract_method_builds()
        => Assert.Empty(Errors("""
            /// <summary>Sent by <see cref="BellRpcContracts.Ring"/>.</summary>
            public static string Use() => nameof(BellRpcContracts.Ring) + typeof(BellRpcContracts).Name;
            """));

    [Fact]
    public void A_contract_its_author_marked_obsolete_builds()
        => Assert.DoesNotContain(Declared().OutputDiagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

    /// <summary>The errors of another assembly's class with this member, as a mod's client or server half would have them.</summary>
    private Diagnostic[] Errors(string member)
        => [.. SourceGeneratorTestHelper.RunGenerators(
                [("Bell.cs", $$"""
                    using Mod.Common;

                    namespace Mod;

                    public static class Bell
                    {
                        {{member}}
                    }
                    """)],
                [new ServerRpcEventGenerator()], output, Sdk, alsoReferenceMetadata: [Declared().OutputCompilation.ToMetadataReference()])
            .OutputDiagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)];

    private SourceGeneratorTestHelper.GeneratorRunResult Declared()
        => SourceGeneratorTestHelper.RunGenerators(
            [("Contracts.cs", Contracts)], [new ServerRpcContractGenerator()], output, Sdk, assemblyName: "Mod.Common");
}
