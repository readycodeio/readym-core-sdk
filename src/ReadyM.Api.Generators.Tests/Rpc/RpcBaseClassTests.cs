using System.Reflection;
using Microsoft.CodeAnalysis;
using ReadyM.Api.Generators;
using Xunit;

namespace ReadyM.Api.Generators.Tests.Rpc;

/// <summary>
/// An RPC class names its contracts and nothing else: the base it needs is written for it, and which
/// side it is on is read off the project rather than off the class. A class that still writes a base
/// keeps the one it wrote, so a mod can drop them one at a time.
/// </summary>
public class RpcBaseClassTests(ITestOutputHelper output)
{
    private static readonly Assembly[] Sdk = [typeof(SDK.Attributes.ClientToClientsAttribute).Assembly];

    /// <summary>
    /// A client mod has no reference to the server SDK, which is what the generators read the side
    /// off. The test assembly references everything, so this is how a client project is described.
    /// </summary>
    private static readonly string[] Client =
    [
        typeof(ReadyM.Relay.Server.Sdk.Rpc.ServerRpcHandlersBase).Assembly.GetName().Name!,
    ];

    private static readonly string[] Server = [];

    private const string Contracts = """
        using ReadyM.Api.Multiplayer;
        using ReadyM.SDK.Attributes;

        namespace Mod.Common;

        [RpcContracts]
        public static partial class Contracts
        {
            [ClientToServer] public static partial void Ping(int value);
            [ServerToClient] public static partial void Pong(int value);
        }
        """;

    private const string Baseless = """
        using ReadyM.Api.Multiplayer;
        using ReadyM.SDK.Attributes;
        using Mod.Common;

        namespace Mod;

        [RpcHandlersFor(typeof(Contracts))]
        public partial class Rpc
        {
        }
        """;

    // -- which side a baseless class lands on ------------------------------------------------------

    /// <summary>Only a server mod can reach the server SDK, which is what makes this a server mod.</summary>
    [Fact]
    public void A_baseless_class_in_a_server_project_is_given_the_server_base()
    {
        var generated = Run(new ServerRpcHandlerGenerator(), Baseless, Server);

        Assert.Contains(
            "\npartial class Rpc : global::ReadyM.Relay.Server.Sdk.Rpc.ServerRpcHandlersBase",
            generated);
        Assert.Contains("partial void OnPing(global::ReadyM.Relay.Server.Sdk.Rpc.RpcContext context, int value);", generated);
        Assert.Contains("public void SendPong(global::ReadyM.Api.Idents.PlayerId recipient, int value)", generated);
    }

    [Fact]
    public void A_baseless_class_in_a_client_project_is_given_the_client_base()
    {
        var generated = Run(new ServerRpcEventGenerator(), Baseless, Client);

        Assert.Contains("\npartial class Rpc : global::ReadyM.Api.Multiplayer.RPC.RpcBase", generated);
        Assert.Contains("public void SendPing(int value)", generated);
        Assert.Contains("partial void OnPong(int value);", generated);
    }

    /// <summary>
    /// Both generators run on a server mod, so exactly one of them has to claim the class or the two
    /// halves each bring an InitRpc.
    /// </summary>
    [Fact]
    public void The_client_generator_writes_nothing_in_a_server_project()
        => Assert.Empty(Run(new ServerRpcEventGenerator(), Baseless, Server));

    [Fact]
    public void The_server_generator_writes_nothing_in_a_client_project()
        => Assert.Empty(Run(new ServerRpcHandlerGenerator(), Baseless, Client));

    // -- a class that still writes its own base ----------------------------------------------------

    [Fact]
    public void A_class_that_writes_the_server_base_keeps_it()
    {
        var generated = Run(new ServerRpcHandlerGenerator(), """
            using ReadyM.Api.Multiplayer;
            using ReadyM.SDK.Attributes;
            using ReadyM.Relay.Server.Sdk.Rpc;
            using Mod.Common;

            namespace Mod;

            [RpcHandlersFor(typeof(Contracts))]
            public partial class Rpc : ServerRpcHandlersBase
            {
            }
            """, Server);

        Assert.Contains("\npartial class Rpc", generated);
        Assert.DoesNotContain("Rpc :", generated);
    }

    /// <summary>
    /// A class that writes the client base is a client wherever it is compiled, so a server project that holds one,
    /// such as the relay's tests, gets the client half for it.
    /// </summary>
    [Fact]
    public void A_class_that_writes_the_client_base_is_a_client_even_in_a_server_project()
    {
        var source = """
            using ReadyM.Api.Multiplayer;
            using ReadyM.SDK.Attributes;
            using ReadyM.Api.Multiplayer.RPC;
            using Mod.Common;

            namespace Mod;

            [RpcHandlersFor(typeof(Contracts))]
            public partial class Rpc : RpcBase
            {
            }
            """;

        Assert.Contains("public void SendPing(int value)", Run(new ServerRpcEventGenerator(), source, Server));
        Assert.Empty(Run(new ServerRpcHandlerGenerator(), source, Server));
    }

    // -- what a parameter is sent with -------------------------------------------------------------

    /// <summary>A value and an id are written and read alike, with the context of the class they are sent from.</summary>
    [Fact]
    public void A_value_and_an_id_are_given_the_context_on_both_sides()
    {
        const string contracts = """
            using LiteNetLib.Utils;
            using ReadyM.Api.Idents;
            using ReadyM.Api.Multiplayer.Serialization;
            using ReadyM.SDK.Attributes;

            namespace Mod.Common;

            public struct Load : INetworkSerializable
            {
                public int Grams;
                public void WriteNetwork(NetDataWriter writer, in NetworkSerializationContext context) => writer.Put(Grams);
                public bool TryReadNetwork(NetDataReader reader, in NetworkSerializationContext context) => reader.TryGetInt(out Grams);
            }

            [RpcContracts]
            public static partial class Contracts
            {
                [ClientToServer] public static partial void Ping(Load load, PlayerId whose);
                [ServerToClient] public static partial void Pong(Load load, PlayerId whose);
            }
            """;

        var client = Run(new ServerRpcEventGenerator(), Baseless, Client, contracts);
        Assert.Contains("load.WriteNetwork(__writer, in SerializationContext);", client);
        Assert.Contains("whose.WriteNetwork(__writer, in SerializationContext);", client);
        Assert.Contains("__ok &= load.TryReadNetwork(__reader, in SerializationContext);", client);
        Assert.Contains("__ok &= whose.TryReadNetwork(__reader, in SerializationContext);", client);

        var server = Run(new ServerRpcHandlerGenerator(), Baseless, Server, contracts);
        Assert.Contains("load.WriteNetwork(__writer, in SerializationContext);", server);
        Assert.Contains("whose.WriteNetwork(__writer, in SerializationContext);", server);
        Assert.Contains("__ok &= load.TryReadNetwork(__reader, in SerializationContext);", server);
        Assert.Contains("__ok &= whose.TryReadNetwork(__reader, in SerializationContext);", server);
    }

    private string Run(IIncrementalGenerator generator, string source, string[] without, string contractsSource = Contracts)
    {
        var contracts = SourceGeneratorTestHelper.RunGenerators(
            [("Contracts.cs", contractsSource)], [new ServerRpcContractGenerator()], output, Sdk,
            assemblyName: "Mod.Common");

        var result = SourceGeneratorTestHelper.RunGenerators(
            [("Rpc.cs", source)], [generator], output, Sdk,
            alsoReferenceMetadata: [contracts.OutputCompilation.ToMetadataReference()],
            withoutReferences: without);

        return string.Concat(result.GeneratedSyntaxTrees.Select(tree => tree.ToString()));
    }
}
