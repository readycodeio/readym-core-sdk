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

        Assert.Contains("SideCompanions(Client = \"Mod.Client\")]", Declaration(shared));
        Assert.Equal(new SideCompanions.Names("Mod.Client", null), ReadBack(shared));
    }

    /// <summary>Both sides stated None is said, so a reader can tell it from an assembly that says nothing.</summary>
    [Fact]
    public void Both_sides_None_declares_with_neither_set()
    {
        var shared = Shared("Mod.Common", client: "None", server: "NONE");

        Assert.Contains("[assembly: global::ReadyM.SDK.Attributes.SideCompanions()]", Declaration(shared));
        Assert.Equal(new SideCompanions.Names(null, null), ReadBack(shared));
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

        Assert.Equal(new SideCompanions.Names("Mod.Game", null), ReadBack(shared));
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

    [Theory]
    [InlineData("X.Common", null, null, "X.Client", "X.Serverside")]
    [InlineData("A.B.Common", null, null, "A.B.Client", "A.B.Serverside")]
    [InlineData("X.Common", "Game", null, "Game", "X.Serverside")]
    [InlineData("X.Common", null, " Host ", "X.Client", "Host")]
    [InlineData("X.Common", "None", "none", null, null)]
    [InlineData("X.Common", " ", "", "X.Client", "X.Serverside")]
    [InlineData("X.Shared", null, null, null, null)]
    [InlineData("X.Shared", "Game", null, "Game", null)]
    [InlineData("Common", null, null, null, null)]
    [InlineData("X.common", null, null, null, null)]
    [InlineData("X.CommonA", null, null, null, null)]
    public void Resolve_takes_a_stated_name_then_the_default(
        string assemblyName, string? client, string? server, string? expectedClient, string? expectedServer)
    {
        Assert.Equal(
            new SideCompanions.Names(expectedClient, expectedServer),
            SideCompanions.Resolve(assemblyName, Options(client, server)));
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
