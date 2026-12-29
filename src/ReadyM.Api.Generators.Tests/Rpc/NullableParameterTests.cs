using System.Reflection;
using Microsoft.CodeAnalysis;
using ReadyM.Api.Generators;
using Xunit;

namespace ReadyM.Api.Generators.Tests.Rpc;

/// <summary>Nullable parameters and members, as they are emitted and without a warning in what is.</summary>
public class NullableParameterTests(ITestOutputHelper output)
{
    private static readonly Assembly[] Common = [typeof(SDK.Attributes.ClientToClientsAttribute).Assembly];

    private static readonly Assembly[] Server = [.. Common, typeof(SDK.Server.Entities.IEntities).Assembly];

    private static readonly Assembly[] Client = [.. Common, typeof(SDK.Client.Entities.IEntities).Assembly];

    private static readonly string[] AsAClientMod = [typeof(ReadyM.Relay.Server.Sdk.Rpc.ServerRpcHandlersBase).Assembly.GetName().Name!];

    private const string Contracts = """
        using System.Collections.Generic;
        using ReadyM.Api.Multiplayer.Generators;
        using ReadyM.Api.Multiplayer.Serialization;
        using ReadyM.SDK.Attributes;

        namespace Other.Common;

        public enum Mood : byte { Calm, Cross }

        [DeriveINetworkSerializable]
        public partial struct Note : INetworkSerializable
        {
            public string? Title;
            public string Text;
            public int? Page;
            public Mood? Mood;
        }

        [RpcContracts]
        public static partial class Contracts
        {
            [ClientToServer, ServerToClient] public static partial void Tell(
                int? count, string? text, Note? note, IReadOnlyList<string?>? words, IReadOnlyList<int?>? numbers,
                IReadOnlyDictionary<string, string?>? names);
        }
        """;

    private const string Arguments
        = "int? count, string? text, Note? note, IReadOnlyList<string?>? words, IReadOnlyList<int?>? numbers, IReadOnlyDictionary<string, string?>? names";

    private static string Handlers(string context, string recipient) => $$"""
        #nullable enable
        using System.Collections.Generic;
        using ReadyM.SDK.Attributes;
        using Other.Common;

        namespace Mod;

        [RpcHandlersFor(typeof(Contracts))]
        public partial class Handlers
        {
            partial void OnTell({{context}}{{Arguments}})
                => SendTell({{recipient}}null, null, null, null, null, null);
        }
        """;

    [Fact]
    public void A_nullable_is_whether_it_is_there_and_then_the_value()
    {
        var client = Generated(RunClient());

        Assert.Contains("__writer.Put(count.HasValue);", client);
        Assert.Contains("if (count.HasValue)", client);
        Assert.Contains("__writer.Put(count.Value);", client);
        Assert.Contains("int? count = default;", client);
        Assert.Contains("__ok &= __reader.TryGetBool(out __hasValue0);", client);
        Assert.Contains("if (__hasValue0)", client);
        Assert.Contains("__ok &= __reader.TryGetInt(out __value0);", client);
        Assert.Contains("count = __value0;", client);
    }

    [Fact]
    public void Nothing_generated_for_a_nullable_warns()
    {
        AssertClean(RunCommon());
        AssertClean(RunClient());
        AssertClean(RunServer());
    }

    // CS1701 is about the versions of the assemblies the test references
    private static void AssertClean(SourceGeneratorTestHelper.GeneratorRunResult result)
    {
        var warnings = string.Join("\n", result.OutputDiagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning && d.Id != "CS1701"));
        Assert.True(warnings.Length == 0, warnings);
    }

    private static string Generated(SourceGeneratorTestHelper.GeneratorRunResult result)
        => string.Concat(result.GeneratedSyntaxTrees.Select(tree => tree.ToString()));

    private SourceGeneratorTestHelper.GeneratorRunResult RunCommon()
        => SourceGeneratorTestHelper.RunGenerators(
            [("Contracts.cs", Contracts)], [new ServerRpcContractGenerator(), new DeriveINetworkSerializableGenerator()], output, Common,
            assemblyName: "Other.Common");

    private SourceGeneratorTestHelper.GeneratorRunResult RunClient()
        => SourceGeneratorTestHelper.RunGenerators(
            [("Handlers.cs", Handlers("", ""))], [new ServerRpcEventGenerator()], output, Client,
            alsoReferenceMetadata: [RunCommon().OutputCompilation.ToMetadataReference()],
            withoutReferences: AsAClientMod);

    private SourceGeneratorTestHelper.GeneratorRunResult RunServer()
        => SourceGeneratorTestHelper.RunGenerators(
            [("Handlers.cs", Handlers("ReadyM.Relay.Server.Sdk.Rpc.RpcContext context, ", "context.Sender, "))],
            [new ServerRpcHandlerGenerator()], output, Server,
            alsoReferenceMetadata: [RunCommon().OutputCompilation.ToMetadataReference()]);
}
