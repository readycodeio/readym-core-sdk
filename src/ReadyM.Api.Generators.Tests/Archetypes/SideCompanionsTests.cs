using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ReadyM.Api.Generators.Archetypes;
using Xunit;

namespace ReadyM.Api.Generators.Tests.Archetypes;

/// <summary>
/// A shared project says who generates the side members of its shapes: <c>SdkClientCompanion</c> and
/// <c>SdkServerCompanion</c> when stated, otherwise the default for an assembly named <c>X.Common</c>. The generator
/// writes that into the shared assembly, where every project that references it reads it back. A project with a side
/// states neither.
/// </summary>
public class SideCompanionsTests(ITestOutputHelper output)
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

    private const string Hint = "ReadyM.SDK.Generated.SideCompanions.g.cs";

    private const string Shapes =
        """
        using ReadyM.SDK.Attributes;

        namespace Mod;

        [ArchetypeMixin(Replication.ServerAuthoritative)]
        public readonly partial struct Curse
        {
            [Predictable]
            public partial bool Active { get; set; }
        }
        """;

    private const string Nothing = "namespace Mod; public static class Nothing { }";

    private SourceGeneratorTestHelper.GeneratorRunResult Project(
        string name,
        string kind,
        string source,
        string? client = null,
        string? server = null,
        bool sides = false)
    {
        var properties = new Dictionary<string, string> { ["build_property.SdkRuntime"] = kind };

        if (client is not null)
            properties["build_property.SdkClientCompanion"] = client;

        if (server is not null)
            properties["build_property.SdkServerCompanion"] = server;

        return SourceGeneratorTestHelper.RunGenerators(
            [($"{name}.cs", source)],
            [new ArchetypeGenerator(), new ArchetypeMixinGenerator(), new SideMembersGenerator()],
            output,
            Sdk,
            assemblyName: name,
            buildProperties: properties,
            withoutReferences: sides ? [] : [ClientHalf, ServerHalf]);
    }

    private SourceGeneratorTestHelper.GeneratorRunResult Shared(string name, string? client = null, string? server = null)
        => Project(name, "Common", Shapes, client, server);

    /// <summary>The generated declaration, or null when the project wrote none.</summary>
    private static string? Declaration(SourceGeneratorTestHelper.GeneratorRunResult run)
        => run.GeneratedSyntaxTrees
            .Where(tree => tree.FilePath.EndsWith(Hint, StringComparison.Ordinal))
            .Select(tree => tree.ToString().Replace("\r\n", "\n"))
            .SingleOrDefault();

    /// <summary>What the emitted assembly says, read back from its metadata the way a referencing project reads it.</summary>
    private SideCompanions.Names? ReadBack(SourceGeneratorTestHelper.GeneratorRunResult run)
    {
        using var image = new MemoryStream();
        var emitted = run.OutputCompilation.Emit(image, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));

        var reader = SourceGeneratorTestHelper.CreateCompilation(
            [("Reader.cs", Nothing)],
            output,
            Sdk,
            assemblyName: "Reader",
            alsoReferenceMetadata: [MetadataReference.CreateFromImage(image.ToArray())]);

        var assembly = reader.SourceModule.ReferencedAssemblySymbols.Single(symbol => symbol.Name == run.OutputCompilation.AssemblyName);

        return SideCompanions.Of(assembly);
    }

    private static Diagnostic[] Reported(SourceGeneratorTestHelper.GeneratorRunResult run)
        => [.. run.DriverRunResult.Diagnostics.Where(d => d.Id.StartsWith("READYM", StringComparison.Ordinal))];

    private static SourceGeneratorTestHelper.BuildProperties Options(string? client, string? server)
    {
        var properties = new Dictionary<string, string>();

        if (client is not null)
            properties["build_property.SdkClientCompanion"] = client;

        if (server is not null)
            properties["build_property.SdkServerCompanion"] = server;

        return new SourceGeneratorTestHelper.BuildProperties(properties);
    }

    // -- the declaration -----------------------------------------------------------------------------------------

    [Fact]
    public void X_Common_with_nothing_stated_declares_X_Client_and_X_Serverside()
    {
        var shared = Shared("Mod.Common");

        Assert.Equal(
            "// <auto-generated/>\n\n[assembly: global::ReadyM.SDK.Attributes.SideCompanions(Client = \"Mod.Client\", Server = \"Mod.Serverside\")]\n",
            Declaration(shared));
        Assert.Equal(new SideCompanions.Names("Mod.Client", "Mod.Serverside"), ReadBack(shared));
        Assert.Empty(Reported(shared));
    }

    [Fact]
    public void A_stated_name_wins_over_the_default()
    {
        var shared = Shared("Mod.Common", client: " Game.Mod ");

        Assert.Equal(new SideCompanions.Names("Game.Mod", "Mod.Serverside"), ReadBack(shared));
    }

    [Fact]
    public void None_leaves_that_side_without_a_companion()
    {
        var shared = Shared("Mod.Common", server: "none");

        Assert.Contains("SideCompanions(Client = \"Mod.Client\", Server = null)]", Declaration(shared));
        Assert.Equal(new SideCompanions.Names("Mod.Client", null, serverOff: true), ReadBack(shared));
    }

    /// <summary>A side switched off is written as null, so a reader can tell it from a side that is not named.</summary>
    [Fact]
    public void Both_sides_None_declares_both_switched_off()
    {
        var shared = Shared("Mod.Common", client: "None", server: "NONE");

        Assert.Contains("[assembly: global::ReadyM.SDK.Attributes.SideCompanions(Client = null, Server = null)]", Declaration(shared));
        Assert.Equal(new SideCompanions.Names(null, null, clientOff: true, serverOff: true), ReadBack(shared));
    }

    [Fact]
    public void A_name_not_ending_in_Common_with_nothing_stated_declares_nothing()
    {
        var shared = Shared("Mod.Shared");

        Assert.Null(Declaration(shared));
        Assert.Null(ReadBack(shared));
    }

    [Fact]
    public void A_name_not_ending_in_Common_declares_what_it_states()
    {
        var shared = Shared("Mod.Shared", client: "Mod.Game");

        Assert.Contains("SideCompanions(Client = \"Mod.Game\")]", Declaration(shared));
        Assert.Equal(new SideCompanions.Names("Mod.Game", null), ReadBack(shared));
    }

    /// <summary>A side that is not named is left out of the declaration and read back as not named, not as switched off.</summary>
    [Fact]
    public void A_side_not_named_is_left_out_and_read_back_as_not_named()
    {
        var shared = Shared("Mod.Shared", server: "Mod.Server");

        Assert.Contains("SideCompanions(Server = \"Mod.Server\")]", Declaration(shared));

        var names = ReadBack(shared);

        Assert.Equal(new SideCompanions.Names(null, "Mod.Server"), names);
        Assert.False(names!.ClientOff);
    }

    [Fact]
    public void A_shared_project_with_no_shapes_writes_no_declaration()
    {
        var shared = Project("Mod.Common", "Common", Nothing, client: "Mod.Game");

        Assert.Null(Declaration(shared));
        Assert.Empty(Reported(shared));
    }

    [Theory]
    [InlineData("Client")]
    [InlineData("Server")]
    [InlineData("Both")]
    public void A_project_with_a_side_writes_no_declaration(string kind)
    {
        var run = Project("Mod.Common", kind, Shapes, sides: true);

        Assert.Null(Declaration(run));
    }

    /// <summary>The SDK's own shared assembly states its two halves, as its name does not end in .Common.</summary>
    [Fact]
    public void The_SDK_names_its_two_halves()
    {
        var reader = SourceGeneratorTestHelper.CreateCompilation([("Reader.cs", Nothing)], output, Sdk, assemblyName: "Reader");
        var sdk = reader.SourceModule.ReferencedAssemblySymbols.Single(symbol => symbol.Name == "ReadyM.SDK");

        Assert.Equal(new SideCompanions.Names(ClientHalf, ServerHalf), SideCompanions.Of(sdk));
    }

    // -- the rule ------------------------------------------------------------------------------------------------

    /// <summary>An expected side: a name, <c>None</c> for switched off, or null for not named.</summary>
    private static SideCompanions.Names Expected(string? client, string? server)
        => new(
            client == "None" ? null : client,
            server == "None" ? null : server,
            clientOff: client == "None",
            serverOff: server == "None");

    [Theory]
    [InlineData("X.Common", null, null, "X.Client", "X.Serverside")]
    [InlineData("A.B.Common", null, null, "A.B.Client", "A.B.Serverside")]
    [InlineData("X.Common", "Game", null, "Game", "X.Serverside")]
    [InlineData("X.Common", null, " Host ", "X.Client", "Host")]
    [InlineData("X.Common", "None", "none", "None", "None")]
    [InlineData("X.Shared", "NONE", null, "None", null)]
    [InlineData("X.Common", " ", "", "X.Client", "X.Serverside")]
    [InlineData("X.Shared", null, null, null, null)]
    [InlineData("X.Shared", "Game", null, "Game", null)]
    [InlineData("Common", null, null, null, null)]
    [InlineData("X.common", null, null, null, null)]
    [InlineData("X.CommonA", null, null, null, null)]
    public void Resolve_takes_a_stated_name_then_the_default(
        string assemblyName, string? client, string? server, string? expectedClient, string? expectedServer)
    {
        Assert.Equal(Expected(expectedClient, expectedServer), SideCompanions.Resolve(assemblyName, Options(client, server)));
    }

    [Theory]
    [InlineData(null, null, false)]
    [InlineData("", " ", false)]
    [InlineData("X", null, true)]
    [InlineData(null, "None", true)]
    public void Stated_is_a_value_that_is_not_blank(string? client, string? server, bool expected)
        => Assert.Equal(expected, SideCompanions.Stated(Options(client, server)));

    // -- what is reported --------------------------------------------------------------------------------------

    /// <summary>A companion states nothing: the shared project names it.</summary>
    [Theory]
    [InlineData("Client", "SdkClientCompanion")]
    [InlineData("ClientHost", "SdkServerCompanion")]
    [InlineData("Server", "SdkClientCompanion")]
    [InlineData("ServerHost", "SdkServerCompanion")]
    [InlineData("Both", "SdkClientCompanion")]
    public void A_companion_stated_in_a_project_with_a_side_is_reported(string kind, string property)
    {
        var run = Project(
            "Mod.Client",
            kind,
            Nothing,
            client: property == "SdkClientCompanion" ? "Mod.Client" : null,
            server: property == "SdkServerCompanion" ? "Mod.Server" : null,
            sides: true);

        var error = Assert.Single(Reported(run));

        Assert.Equal("READYM058", error.Id);
        Assert.Equal(DiagnosticSeverity.Error, error.Severity);
        Assert.Equal(
            $"SdkClientCompanion or SdkServerCompanion is stated in this project, which is for a side (SdkRuntime is '{kind}'): "
            + "a companion states nothing, the shared project names it; state the property in the shared project",
            error.GetMessage());
    }

    /// <summary>
    /// The shapes have members of both sides and nothing would generate them: the shared project is told to name a
    /// companion for each, once per side.
    /// </summary>
    [Fact]
    public void A_shared_project_whose_shapes_have_side_members_and_that_names_no_companion_is_reported()
    {
        var shared = Shared("Mod.Shared");

        var errors = Reported(shared).OrderBy(d => d.GetMessage(), StringComparer.Ordinal).ToArray();

        Assert.Equal(2, errors.Length);
        Assert.All(errors, error => Assert.Equal("READYM062", error.Id));
        Assert.All(errors, error => Assert.Equal(DiagnosticSeverity.Error, error.Severity));
        Assert.Equal(
            "'Mod.Shared' declares shapes with members generated for the client, such as Curse.PredictActive, and names "
            + "no client companion to generate them: set SdkClientCompanion to the assembly name of its client project, "
            + "or to None if it has none",
            errors[0].GetMessage());
        Assert.Equal(
            "'Mod.Shared' declares shapes with members generated for the server, such as the walk by view of Curse (a "
            + "plain foreach over its query), and names no server companion to generate them: set SdkServerCompanion to the assembly "
            + "name of its server project, or to None if it has none",
            errors[1].GetMessage());
    }

    [Theory]
    [InlineData("Mod.Common", null, null)]
    [InlineData("Mod.Shared", "None", "None")]
    [InlineData("Mod.Shared", "Mod.Game", "Mod.Server")]
    public void A_shared_project_that_names_or_switches_off_its_companions_is_not_reported(
        string name,
        string? client,
        string? server)
    {
        var shared = Shared(name, client: client, server: server);

        Assert.Empty(Reported(shared));
    }

    /// <summary>Without a guess, a shape still has its walk by view on each side, so both companions are asked for.</summary>
    [Fact]
    public void A_shared_project_whose_shapes_have_nothing_to_guess_still_needs_both_companions()
    {
        var shared = Project("Mod.Shared", "Common", Shapes.Replace("[Predictable]", string.Empty));

        Assert.Equal(2, Reported(shared).Count(d => d.Id == "READYM062"));
        Assert.Contains(Reported(shared), d => d.GetMessage().Contains("such as the walk by view of Curse"));
    }

    /// <summary>A build passes every compiler-visible property, set or not, so a blank one is not a stated one.</summary>
    [Fact]
    public void A_blank_companion_property_in_a_project_with_a_side_is_not_reported()
    {
        var run = Project("Mod.Client", "Client", Nothing, client: "", server: " ", sides: true);

        Assert.Empty(Reported(run));
    }

    // -- the pipeline ----------------------------------------------------------------------------------------------

    /// <summary>The declaration is part of what the plan is compared by: an edit that changes nothing leaves it cached.</summary>
    [Fact]
    public void An_edit_that_changes_no_shape_leaves_the_declaration_cached()
    {
        var compilation = SourceGeneratorTestHelper.CreateCompilation(
            [("Mod.Common.cs", Shapes)],
            output,
            Sdk,
            assemblyName: "Mod.Common",
            withoutReferences: [ClientHalf, ServerHalf]);

        var properties = new SourceGeneratorTestHelper.BuildProperties(
            new Dictionary<string, string> { ["build_property.SdkRuntime"] = "Common" });

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new SideMembersGenerator().AsSourceGenerator()],
            optionsProvider: properties,
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

        driver = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);
        Assert.Contains(driver.GetRunResult().GeneratedTrees, tree => tree.FilePath.EndsWith(Hint, StringComparison.Ordinal));

        var edited = compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText("namespace Elsewhere { public class Unrelated { } }", cancellationToken: TestContext.Current.CancellationToken));

        driver = driver.RunGenerators(edited, TestContext.Current.CancellationToken);

        var outputs = driver.GetRunResult().Results.Single().TrackedOutputSteps.SelectMany(step => step.Value).SelectMany(step => step.Outputs).ToList();

        Assert.NotEmpty(outputs);
        Assert.All(outputs, step => Assert.True(
            step.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged,
            $"an output was {step.Reason}"));
    }
}
