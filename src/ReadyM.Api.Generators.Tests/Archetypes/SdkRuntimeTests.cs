using System.Reflection;
using Microsoft.CodeAnalysis;
using ReadyM.Api.Generators.Analyzers;
using ReadyM.Api.Generators.Archetypes;
using Xunit;

namespace ReadyM.Api.Generators.Tests.Archetypes;

/// <summary>
/// The one setting for which side a project is for: guessed from the halves it references, overridden by saying so,
/// and what the client side restricts.
/// </summary>
public class SdkRuntimeTests(ITestOutputHelper output)
{
    private static readonly Assembly[] Sdk =
    [
        typeof(SDK.Attributes.ArchetypeAttribute).Assembly,
        typeof(SDK.Chunks.ChunkSlot).Assembly,
        typeof(SDK.Server.Entities.IEntities).Assembly,
        typeof(SDK.Client.Entities.IEntities).Assembly,
        typeof(Api.Multiplayer.ECS.Components.INetworkedComponent).Assembly
    ];

    private const string ClientHalf = "ReadyM.SDK.Client";
    private const string ServerHalf = "ReadyM.SDK.Server";

    private const string Declarations =
        """
        using ReadyM.SDK.Attributes;

        namespace Mod;

        [ArchetypeMixin(Replication.OwnershipBased)]
        public readonly partial struct Vitals
        {
            public partial int Hp { get; set; }
        }
        """;

    private const string Use =
        """
        namespace Mod;

        public static class Use
        {
            public static void Run(Vitals vitals)
            {
                vitals.Hp = 5;
            }
        }
        """;

    /// <summary>The halves left out of a compilation, so it sees only the ones a project of that kind references.</summary>
    private static string[] Without(bool client, bool server)
        => [.. new[] { client ? null : ClientHalf, server ? null : ServerHalf }.OfType<string>()];

    private static Dictionary<string, string> Properties(string? runtime)
        => runtime is null ? [] : new() { ["build_property.SdkRuntime"] = runtime };

    private SdkSupportKind Side(bool client, bool server, string? runtime)
    {
        var compilation = SourceGeneratorTestHelper.CreateCompilation(
            [("Declarations.cs", Declarations)], output, Sdk, withoutReferences: Without(client, server));

        return SdkRuntime.Of(compilation, new SourceGeneratorTestHelper.BuildProperties(Properties(runtime)));
    }

    // -- the guess ----------------------------------------------------------------------------------

    [Theory]
    [InlineData(true, false, "Client")]
    [InlineData(false, true, "Server")]
    [InlineData(true, true, "Both")]
    [InlineData(false, false, "Common")]
    public void Auto_follows_the_referenced_halves(bool client, bool server, string expected)
        => Assert.Equal(expected, Side(client, server, "Auto").ToString());

    [Theory]
    [InlineData(true, false, "Client")]
    [InlineData(false, true, "Server")]
    [InlineData(true, true, "Both")]
    [InlineData(false, false, "Common")]
    public void Unset_follows_the_referenced_halves(bool client, bool server, string expected)
        => Assert.Equal(expected, Side(client, server, null).ToString());

    // -- a stated side ------------------------------------------------------------------------------

    [Theory]
    [InlineData("Client", "Client")]
    [InlineData("Server", "Server")]
    [InlineData("ClientHost", "ClientHost")]
    [InlineData("ServerHost", "ServerHost")]
    [InlineData("Both", "Both")]
    [InlineData("Common", "Common")]
    [InlineData("CommonHost", "CommonHost")]
    [InlineData("clienthost", "ClientHost")]
    [InlineData("SERVER", "Server")]
    public void A_stated_value_is_honoured_whatever_is_referenced(string stated, string expected)
    {
        Assert.Equal(expected, Side(client: true, server: false, stated).ToString());
        Assert.Equal(expected, Side(client: false, server: true, stated).ToString());
        Assert.Equal(expected, Side(client: true, server: true, stated).ToString());
        Assert.Equal(expected, Side(client: false, server: false, stated).ToString());
    }

    // -- an unknown value ---------------------------------------------------------------------------

    [Fact]
    public void An_unknown_value_falls_back_to_the_guess()
    {
        Assert.Equal(SdkSupportKind.Client, Side(client: true, server: false, "Clinet"));
        Assert.Equal(SdkSupportKind.Both, Side(client: true, server: true, "Clinet"));
    }

    [Fact]
    public void An_unknown_value_is_reported_with_the_allowed_ones()
    {
        var result = SourceGeneratorTestHelper.RunGenerators(
            [("Declarations.cs", Declarations)],
            [new ArchetypeGenerator(), new ArchetypeMixinGenerator()],
            output,
            Sdk,
            buildProperties: Properties("Clinet"));

        var reported = Assert.Single(result.DriverRunResult.Diagnostics, d => d.Id == "READYM054");

        Assert.Equal(DiagnosticSeverity.Error, reported.Severity);

        var message = reported.GetMessage();
        Assert.Contains("Clinet", message);

        foreach (var allowed in new[] { "Auto", "Common", "Client", "Server", "CommonHost", "ClientHost", "ServerHost", "Both" })
            Assert.Contains(allowed, message);
    }

    /// <summary>
    /// Only the member names count. A number or a list parses as an enum value too, and would be honoured without a word.
    /// </summary>
    [Theory]
    [InlineData("1")]
    [InlineData("3")]
    [InlineData("None")]
    [InlineData("Client,Server")]
    [InlineData("Client, Server")]
    public void A_number_or_a_list_is_reported_and_falls_back_to_the_guess(string stated)
    {
        Assert.Equal(SdkSupportKind.Server, Side(client: false, server: true, stated));

        var result = SourceGeneratorTestHelper.RunGenerators(
            [("Declarations.cs", Declarations)],
            [new ArchetypeGenerator(), new ArchetypeMixinGenerator()],
            output,
            Sdk,
            buildProperties: Properties(stated));

        Assert.Single(result.DriverRunResult.Diagnostics, d => d.Id == "READYM054");
    }

    [Theory]
    [InlineData(" Client ", "Client")]
    [InlineData("	ServerHost	", "ServerHost")]
    [InlineData(" auto ", "Both")]
    public void A_padded_value_is_honoured_and_not_reported(string stated, string expected)
    {
        Assert.Equal(expected, Side(client: true, server: true, stated).ToString());

        var result = SourceGeneratorTestHelper.RunGenerators(
            [("Declarations.cs", Declarations)],
            [new ArchetypeGenerator(), new ArchetypeMixinGenerator()],
            output,
            Sdk,
            buildProperties: Properties(stated));

        Assert.DoesNotContain(result.DriverRunResult.Diagnostics, d => d.Id == "READYM054");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Auto")]
    [InlineData("ClientHost")]
    public void A_known_value_or_none_is_not_reported(string? runtime)
    {
        var result = SourceGeneratorTestHelper.RunGenerators(
            [("Declarations.cs", Declarations)],
            [new ArchetypeGenerator(), new ArchetypeMixinGenerator()],
            output,
            Sdk,
            buildProperties: Properties(runtime));

        Assert.DoesNotContain(result.DriverRunResult.Diagnostics, d => d.Id == "READYM054");
    }

    // -- what the client side restricts ---------------------------------------------------------------

    private const string ChunkSetter = "chunk, int index, in global::ReadyM.SDK.Entities.EntityHandle handle, int value";

    private string Generated(bool client, bool server, string? runtime)
    {
        var result = SourceGeneratorTestHelper.RunGenerators(
            [("Declarations.cs", Declarations)],
            [new ArchetypeGenerator(), new ArchetypeMixinGenerator()],
            output,
            Sdk,
            buildProperties: Properties(runtime),
            withoutReferences: Without(client, server));

        return string.Concat(result.GeneratedSyntaxTrees.Select(tree => tree.ToString()));
    }

    private Diagnostic[] Written(bool client, bool server, string? runtime)
    {
        var properties = Properties(runtime);

        var result = SourceGeneratorTestHelper.RunGenerators(
            [("Declarations.cs", Declarations), ("Use.cs", Use)],
            [new ArchetypeGenerator(), new ArchetypeMixinGenerator()],
            output,
            Sdk,
            buildProperties: properties,
            withoutReferences: Without(client, server));

        return
        [
            .. SourceGeneratorTestHelper.Analyze(result.OutputCompilation, new ReplicatedWriteAnalyzer(), properties)
                .Where(d => d.Id is "READYM017" or "READYM019")
        ];
    }

    [Fact]
    public void Client_alone_has_no_chunk_setter_for_a_replicated_value()
        => Assert.DoesNotContain(ChunkSetter, Generated(client: true, server: false, null));

    [Fact]
    public void Client_alone_refuses_a_write_to_a_replicated_value()
        => Assert.Single(Written(client: true, server: false, null), d => d.Id == "READYM017");

    [Fact]
    public void A_stated_client_refuses_a_write_whatever_is_referenced()
        => Assert.Single(Written(client: true, server: true, "Client"), d => d.Id == "READYM017");

    [Theory]
    [InlineData(true, false, "ClientHost")]
    [InlineData(false, true, "ServerHost")]
    [InlineData(false, true, "Server")]
    [InlineData(true, true, "Both")]
    [InlineData(false, false, "Common")]
    [InlineData(false, false, "CommonHost")]
    [InlineData(true, true, null)]
    [InlineData(false, true, null)]
    [InlineData(false, false, null)]
    public void Every_other_side_writes_what_it_likes(bool client, bool server, string? runtime)
        => Assert.Empty(Written(client, server, runtime));

    [Theory]
    [InlineData(true, false, "ClientHost")]
    [InlineData(false, true, "Server")]
    [InlineData(false, true, "ServerHost")]
    [InlineData(true, true, "Both")]
    [InlineData(false, false, "Common")]
    [InlineData(false, false, "CommonHost")]
    [InlineData(true, true, null)]
    [InlineData(false, true, null)]
    public void Every_other_side_keeps_its_chunk_setters(bool client, bool server, string? runtime)
        => Assert.Contains(ChunkSetter, Generated(client, server, runtime));

    [Theory]
    [InlineData("Common", false)]
    [InlineData("Client", false)]
    [InlineData("Server", false)]
    [InlineData("CommonHost", true)]
    [InlineData("ClientHost", true)]
    [InlineData("ServerHost", true)]
    [InlineData("Both", true)]
    public void Only_the_host_kinds_are_hosts(string kind, bool host)
        => Assert.Equal(host, SdkRuntime.IsHost(Enum.Parse<SdkSupportKind>(kind)));

    [Fact]
    public void Only_the_client_restricts_writes()
    {
        foreach (var kind in Enum.GetValues<SdkSupportKind>())
            Assert.Equal(kind == SdkSupportKind.Client, SdkRuntime.RestrictsWrites(kind));
    }
}
