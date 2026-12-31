using System.Reflection;
using Microsoft.CodeAnalysis;
using ReadyM.Api.Generators;
using ReadyM.Api.Generators.Archetypes;
using Xunit;

namespace ReadyM.Api.Generators.Tests.Rpc;

/// <summary>
/// A shape is an RPC parameter like any other to the mod, and travels as its entity's network id: written by every
/// sender, read where the message arrives and looked up before the handler runs. What happens when the lookup fails is what the
/// contract says. Only a shape whose entities can have a network id may be one.
/// </summary>
public class EntityParameterTests(ITestOutputHelper output)
{
    private static readonly Assembly[] Common =
    [
        typeof(SDK.Attributes.ClientToClientsAttribute).Assembly,
        typeof(SDK.Attributes.ArchetypeAttribute).Assembly
    ];

    private static readonly Assembly[] Server = [.. Common, typeof(SDK.Server.Entities.IEntities).Assembly];

    private static readonly Assembly[] Client = [.. Common, typeof(SDK.Client.Entities.IEntities).Assembly];

    private static readonly string[] AsAClientMod =
    [
        typeof(ReadyM.Relay.Server.Sdk.Rpc.ServerRpcHandlersBase).Assembly.GetName().Name!,
    ];

    private const string Shapes = """
        using ReadyM.SDK.Attributes;

        namespace Other.Common;

        [Archetype]
        public readonly partial struct Hero { }

        [ArchetypeMixin(Replication.Anyone)]
        public readonly partial struct Vitals
        {
            public partial int Hp { get; set; }
        }

        [Archetype(Networked = false)]
        public readonly partial struct Prop { }

        [ArchetypeMixin(Replication.None)]
        public readonly partial struct Marker
        {
            public partial int Hue { get; set; }
        }
        """;

    private const string Contracts = """
        using ReadyM.Api.Multiplayer;
        using ReadyM.SDK.Attributes;

        namespace Other.Common;

        [RpcContracts]
        public static partial class Contracts
        {
            [ClientToServer] public static partial void Ask(Hero hero, Vitals? vitals, int power);
            [ServerToClient] public static partial void Tell(Hero hero, Hero? other);
            [ClientToClients(RelayMode.GlobalOthers)] public static partial void Hit(Hero attacker, Hero? target, int damage);
        }
        """;

    private const string ServerHandlers = """
        using ReadyM.Api.Multiplayer;
        using ReadyM.SDK.Attributes;
        using ReadyM.Relay.Server.Sdk.Rpc;
        using Other.Common;

        namespace Mod;

        [RpcHandlersFor(typeof(Contracts))]
        public partial class Referee
        {
            partial void OnAsk(RpcContext context, Hero hero, Vitals? vitals, int power) => SendTell(context.Sender, hero, null);
        }
        """;

    private const string ClientHandlers = """
        using ReadyM.Api.Idents;
        using ReadyM.Api.Multiplayer;
        using ReadyM.SDK.Attributes;
        using Other.Common;

        namespace Mod;

        [RpcHandlersFor(typeof(Contracts))]
        public partial class Events
        {
            partial void OnTell(Hero hero, Hero? other) => SendAsk(hero, null, 1);

            partial void OnHit(PlayerId sender, Hero attacker, Hero? target, int damage) => SendHit(attacker, target, damage);
        }
        """;

    private const string NoHandlers = """
        using ReadyM.SDK.Attributes;
        using Other.Common;

        namespace Mod;

        [RpcHandlersFor(typeof(Contracts))]
        public partial class Events { }
        """;

    private const string EntitySerialization = "global::ReadyM.SDK.Entities.RpcShapeSerializationHelper";

    private const string ServerEntitySerialization = "global::ReadyM.SDK.Server.Entities.ServerRpcShapeSerializationHelper";

    // -- the mod's side of it --------------------------------------------------------------------------

    [Fact]
    public void A_server_with_entity_handlers_compiles() => AssertCompiles(RunServer());

    [Fact]
    public void A_client_with_entity_handlers_compiles() => AssertCompiles(RunClient());

    [Fact]
    public void The_handlers_take_the_shapes_themselves()
    {
        var server = Generated(RunServer());
        var client = Generated(RunClient());

        Assert.Contains("partial void OnAsk(global::ReadyM.Relay.Server.Sdk.Rpc.RpcContext context, global::Other.Common.Hero hero, global::Other.Common.Vitals? vitals, int power);", server);
        Assert.Contains("public void SendTell(global::ReadyM.Api.Idents.PlayerId recipient, global::Other.Common.Hero hero, global::Other.Common.Hero? other)", server);
        Assert.Contains("partial void OnTell(global::Other.Common.Hero hero, global::Other.Common.Hero? other);", client);
        Assert.Contains("public void SendAsk(global::Other.Common.Hero hero, global::Other.Common.Vitals? vitals, int power)", client);
    }

    // -- the wire ------------------------------------------------------------------------------------

    [Fact]
    public void Every_sender_writes_the_entity_and_a_nullable_one_may_be_absent()
    {
        var server = Generated(RunServer());
        var client = Generated(RunClient());

        Assert.Contains($"{EntitySerialization}.Write(__writer, hero, in SerializationContext);", server);
        Assert.Contains($"{EntitySerialization}.WriteOptional(__writer, other, in SerializationContext);", server);
        Assert.Contains($"{EntitySerialization}.Write(__writer, hero, in SerializationContext);", client);
        Assert.Contains($"{EntitySerialization}.WriteOptional(__writer, vitals, in SerializationContext);", client);
        Assert.Contains($"{EntitySerialization}.Write(__writer, attacker, in SerializationContext);", client);
    }

    /// <summary>The server handles a message on the thread its world changes on, so it looks up as it reads.</summary>
    [Fact]
    public void The_server_runs_the_handler_whatever_a_lookup_finds()
    {
        var server = Generated(RunServer());

        Assert.Contains($"__ok &= {ServerEntitySerialization}.TryRead(this, __reader, out global::Other.Common.Hero hero, out _);", server);
        Assert.Contains($"__ok &= {ServerEntitySerialization}.TryReadOptional(this, __reader, out global::Other.Common.Vitals? vitals, out _);", server);
    }

    [Fact]
    public void The_contract_says_what_an_invalid_entity_does()
    {
        const string contracts = """
            using Microsoft.Extensions.Logging;
            using ReadyM.SDK.Attributes;

            namespace Other.Common;

            [RpcContracts]
            public static partial class Contracts
            {
                [ServerToClient]
                public static partial void Tell(
                    [RpcInvalidArg(RpcArgMode.InvalidAsDefault)] Hero passed,
                    [RpcInvalidArg(RpcArgMode.Skip)] Hero skipped,
                    [RpcInvalidArg(RpcArgMode.Report)] Hero reported,
                    [RpcInvalidArg(RpcArgMode.Report, LogLevel.Critical)] Hero? critical);
            }
            """;
        var client = Generated(RunClient(contracts, NoHandlers));

        Assert.Contains($"__ok &= {EntitySerialization}.TryRead(this, __reader, out global::Other.Common.Hero passed, out _);", client);
        Assert.Contains($"__ok &= {EntitySerialization}.TryRead(this, __reader, out global::Other.Common.Hero skipped, out var __skippedValid);", client);
        Assert.Contains($"__ok &= {EntitySerialization}.TryRead(this, __reader, out global::Other.Common.Hero reported, out var __reportedValid, (global::Microsoft.Extensions.Logging.LogLevel)3, \"Events.OnTell\", \"reported\");", client);
        Assert.Contains($"__ok &= {EntitySerialization}.TryReadOptional(this, __reader, out global::Other.Common.Hero? critical, out var __criticalValid, (global::Microsoft.Extensions.Logging.LogLevel)5, \"Events.OnTell\", \"critical\");", client);
        Assert.DoesNotContain("__passedValid", client);
        foreach (var parameter in new[] { "skipped", "reported", "critical" })
            Assert.True(client.IndexOf($"if (!__{parameter}Valid)", StringComparison.Ordinal) > client.IndexOf("if (!__ok)", StringComparison.Ordinal));
    }

    /// <summary>
    /// A client hands the game thread the message, and reads and looks the entities up there, where the entities they
    /// name are created and deleted.
    /// </summary>
    [Fact]
    public void A_client_reads_and_looks_up_entities_on_the_game_thread()
    {
        var client = Generated(RunClient());
        var hit = client[client.IndexOf("case global::Other.Common.ServerRpcManifest.HitCode:", StringComparison.Ordinal)..];
        hit = hit[..hit.IndexOf("break;\n            }", StringComparison.Ordinal)];

        var gameThread = hit.IndexOf("RunOnGameThread(() =>", StringComparison.Ordinal);
        var read = hit.IndexOf(
            $"__ok &= {EntitySerialization}.TryRead(this, __reader, out global::Other.Common.Hero attacker, out _);",
            StringComparison.Ordinal);
        var handler = hit.IndexOf("OnHit(sender, attacker, target, damage);", StringComparison.Ordinal);

        Assert.True(gameThread >= 0 && read > gameThread && read < handler, "the entity is read and looked up on the game thread, before the handler");
        AssertReleasedInFinally(hit, handler);
        Assert.Contains(
            $"__ok &= {EntitySerialization}.TryReadOptional(this, __reader, out global::Other.Common.Hero? target, out _);",
            hit);
        Assert.Contains("__ok &= __reader.TryGetInt(out damage);", hit);
    }

    [Fact]
    public void A_message_without_entities_is_read_on_the_game_thread_too()
    {
        var client = Generated(RunClient(contracts: """
            using ReadyM.Api.Multiplayer;
            using ReadyM.SDK.Attributes;

            namespace Other.Common;

            [RpcContracts]
            public static partial class Contracts
            {
                [ServerToClient] public static partial void Tell(int value);
            }
            """, handlers: NoHandlers));

        var tell = client[client.IndexOf("TellCode:", StringComparison.Ordinal)..];
        tell = tell[..tell.IndexOf("break;", StringComparison.Ordinal)];
        var gameThread = tell.IndexOf("RunOnGameThread(() =>", StringComparison.Ordinal);
        var read = tell.IndexOf("__ok &= __reader.TryGetInt(out value);", StringComparison.Ordinal);
        var handler = tell.IndexOf("OnTell(value);", StringComparison.Ordinal);

        Assert.True(gameThread >= 0 && read > gameThread && read < handler, "the value is read on the game thread, before the handler");
        AssertReleasedInFinally(tell, handler);
        Assert.DoesNotContain("SerializationHelper", client);
    }

    /// <summary>A code the class does not know still gives it the message, which it then has to release.</summary>
    [Fact]
    public void A_message_of_an_unknown_code_is_released()
    {
        var client = Generated(RunClient());

        foreach (var dispatcher in (string[])["void OnServerEvent(", "void OnClientEvent("])
        {
            var unknown = client[client.IndexOf(dispatcher, StringComparison.Ordinal)..];
            unknown = unknown[unknown.IndexOf("default:", StringComparison.Ordinal)..];
            unknown = unknown[..unknown.IndexOf("break;", StringComparison.Ordinal)];
            Assert.Contains("__reader.Release();", unknown);
        }
    }

    private static void AssertReleasedInFinally(string dispatch, int handler)
    {
        var last = dispatch.IndexOf("finally", StringComparison.Ordinal);
        var release = dispatch.IndexOf("__reader.Release();", StringComparison.Ordinal);

        Assert.True(last > handler && release > last, "the message is released in a finally after the handler");
    }

    // -- what cannot be sent -------------------------------------------------------------------------

    [Fact]
    public void A_shape_that_is_never_networked_is_an_error()
    {
        var diagnostics = ContractDiagnostics("""
            using ReadyM.Api.Multiplayer;
            using ReadyM.SDK.Attributes;

            namespace Other.Common;

            [RpcContracts]
            public static partial class Contracts
            {
                [ClientToServer] public static partial void Place(Prop prop, Marker? marker, Hero hero);
            }
            """);

        var errors = diagnostics.Where(d => d.Id == "SRPC008").ToList();

        Assert.Equal(2, errors.Count);
        Assert.All(errors, d => Assert.Equal(DiagnosticSeverity.Error, d.Severity));
        Assert.Contains(errors, d => d.GetMessage().Contains("'prop'") && d.GetMessage().Contains("Prop"));
        Assert.Contains(errors, d => d.GetMessage().Contains("'marker'") && d.GetMessage().Contains("Marker"));
    }

    [Fact]
    public void Networked_shapes_are_not_an_error()
        => Assert.DoesNotContain(ContractDiagnostics(Contracts), d => d.Id == "SRPC008");

    [Theory]
    [InlineData("int")]
    [InlineData("string")]
    [InlineData("LogLevel")]
    [InlineData("Vector3")]
    [InlineData("NativeString64")]
    [InlineData("PlayerId")]
    [InlineData("FullCellId")]
    [InlineData("Load")]
    [InlineData("Hero")]
    [InlineData("Hero?")]
    [InlineData("NativeList<int>.ReadOnly")]
    [InlineData("NativeDictionary<int, Load, IntHash>.ReadOnly")]
    [InlineData("IReadOnlyList<string>")]
    [InlineData("IReadOnlyDictionary<PlayerId, Load>")]
    [InlineData("int?")]
    [InlineData("Load?")]
    [InlineData("string?")]
    [InlineData("IReadOnlyList<int?>")]
    [InlineData("IReadOnlyList<string?>?")]
    [InlineData("IReadOnlyDictionary<int, Load?>?")]
    public void These_can_be_sent(string type)
        => Assert.DoesNotContain(ParameterErrors(type), id => id.StartsWith("SRPC", StringComparison.Ordinal));

    [Theory]
    [InlineData("NativeList<int>", "'NativeList<int>' cannot be sent: use 'NativeList<int>.ReadOnly'")]
    [InlineData("NativeDictionary<int, float, IntHash>", "cannot be sent: use 'NativeDictionary<int, float, IntHash>.ReadOnly'")]
    [InlineData("int[]", "'int[]' cannot be sent: use 'IReadOnlyList<int>'")]
    [InlineData("List<string>", "'List<string>' cannot be sent: use 'IReadOnlyList<string>'")]
    [InlineData("IEnumerable<int>", "cannot be sent: use 'IReadOnlyList<int>'")]
    [InlineData("HashSet<int>", "cannot be sent: use 'IReadOnlyList<int>'")]
    [InlineData("Dictionary<int, string>", "cannot be sent: use 'IReadOnlyDictionary<int, string>'")]
    [InlineData("IReadOnlyList<Hero>", "a collection cannot hold archetypes or mixins")]
    [InlineData("IReadOnlyDictionary<int, Hero>", "a collection cannot hold archetypes or mixins")]
    [InlineData("IReadOnlyList<IReadOnlyList<int>>", "because its 'IReadOnlyList<int>' cannot be")]
    [InlineData("Reference", "it is a class, and what is sent has to be a struct")]
    [InlineData("OldId", "implement INetworkSerializable instead of INetSerializable")]
    [InlineData("IReadOnlyList<OldId>", "because its 'OldId' cannot be: implement INetworkSerializable instead of INetSerializable")]
    [InlineData("Guid?", "'Guid' cannot be sent")]
    [InlineData("OldId?", "'OldId' cannot be sent: implement INetworkSerializable instead of INetSerializable")]
    [InlineData("IReadOnlyList<Guid?>", "because its 'Guid' cannot be")]
    [InlineData("IReadOnlyList<Hero?>", "a collection cannot hold archetypes or mixins")]
    [InlineData("NativeList<int>.ReadOnly?", "'NativeList<int>.ReadOnly?' cannot be sent: use 'NativeList<int>.ReadOnly'")]
    [InlineData("IReadOnlyDictionary<int?, string>", "'IReadOnlyDictionary<int?, string>' cannot be sent: a key cannot be null")]
    [InlineData("object", "'object' cannot be sent")]
    [InlineData("Guid", "'Guid' cannot be sent")]
    public void These_cannot_be_sent_and_the_error_says_what_can(string type, string error)
    {
        var problem = Assert.Single(ParameterErrors(type), message => message.StartsWith("SRPC009", StringComparison.Ordinal));

        Assert.Contains("Parameter 'argument' of 'Ask'", problem);
        Assert.Contains(error, problem);
    }

    [Theory]
    [InlineData("int")]
    [InlineData("PlayerId")]
    [InlineData("IReadOnlyList<int>")]
    public void What_to_do_about_an_invalid_argument_is_an_error_on_anything_but_an_entity(string type)
        => Assert.Single(ParameterErrors($"[RpcInvalidArg(RpcArgMode.Skip)] {type}"), message => message.StartsWith("SRPC010", StringComparison.Ordinal));

    [Fact]
    public void What_to_do_about_an_invalid_argument_is_no_error_on_an_entity()
        => Assert.Empty(ParameterErrors("[RpcInvalidArg(RpcArgMode.Skip)] Vitals?"));

    /// <summary>The errors of a contract with this one parameter, each after its id.</summary>
    private List<string> ParameterErrors(string parameter)
        => [.. ContractDiagnostics($$"""
            using System;
            using System.Collections.Generic;
            using System.Numerics;
            using LiteNetLib.Utils;
            using Microsoft.Extensions.Logging;
            using ReadyM.Api.Idents;
            using ReadyM.Api.Multiplayer.Serialization;
            using ReadyM.Native.Container;
            using ReadyM.SDK.Attributes;

            namespace Other.Common;

            public struct Load : INetworkSerializable
            {
                public int Grams;
                public void WriteNetwork(NetDataWriter writer, in NetworkSerializationContext context) => writer.Put(Grams);
                public bool TryReadNetwork(NetDataReader reader, in NetworkSerializationContext context) => reader.TryGetInt(out Grams);
            }

            public sealed class Reference : INetworkSerializable
            {
                public void WriteNetwork(NetDataWriter writer, in NetworkSerializationContext context) { }
                public bool TryReadNetwork(NetDataReader reader, in NetworkSerializationContext context) => true;
            }

            public struct OldId : INetSerializable
            {
                public void Serialize(NetDataWriter writer) { }
                public void Deserialize(NetDataReader reader) { }
            }

            [RpcContracts]
            public static partial class Contracts
            {
                [ClientToServer] public static partial void Ask({{parameter}} argument);
            }
            """).Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => $"{d.Id} {d.GetMessage()}")];

    private static void AssertCompiles(SourceGeneratorTestHelper.GeneratorRunResult result)
        => Assert.Empty(result.OutputDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));

    private static string Generated(SourceGeneratorTestHelper.GeneratorRunResult result)
        => string.Concat(result.GeneratedSyntaxTrees.Select(tree => tree.ToString())).Replace("\r\n", "\n");

    private SourceGeneratorTestHelper.GeneratorRunResult RunServer()
        => SourceGeneratorTestHelper.RunGenerators(
            [("Referee.cs", ServerHandlers)], [new ServerRpcHandlerGenerator()], output, Server,
            alsoReferenceMetadata: [RunCommon(Contracts).OutputCompilation.ToMetadataReference()]);

    private SourceGeneratorTestHelper.GeneratorRunResult RunClient(string contracts = Contracts, string handlers = ClientHandlers)
        => SourceGeneratorTestHelper.RunGenerators(
            [("Events.cs", handlers)], [new ServerRpcEventGenerator()], output, Client,
            alsoReferenceMetadata: [RunCommon(contracts).OutputCompilation.ToMetadataReference()],
            withoutReferences: AsAClientMod);

    private List<Diagnostic> ContractDiagnostics(string contracts)
        => [.. RunCommon(contracts).CompilationDiagnostics];

    /// <summary>The mod's Common project, where the contracts and the shapes they name live together.</summary>
    private SourceGeneratorTestHelper.GeneratorRunResult RunCommon(string contracts)
        => SourceGeneratorTestHelper.RunGenerators(
            [("Shapes.cs", Shapes), ("Contracts.cs", contracts)],
            [new ArchetypeGenerator(), new ArchetypeMixinGenerator(), new ServerRpcContractGenerator()],
            output, Common,
            assemblyName: "Other.Common");
}
