using System.Reflection;
using Microsoft.CodeAnalysis;
using ReadyM.Api.Generators.Analyzers;
using ReadyM.Api.Generators.Archetypes;
using Xunit;

namespace ReadyM.Api.Generators.Tests.Analyzers;

/// <summary>
/// READYM060: a side member the compiler cannot find, said again as what is wrong and what to do, at the place the
/// compiler reports it.
/// </summary>
public class SideMemberUseAnalyzerTests(ITestOutputHelper output)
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

    /// <summary>A predictable value of its own, one included under a prefix, and one put on an archetype by a mixin.</summary>
    private const string Shapes =
        """
        using ReadyM.SDK.Attributes;

        namespace Mod;

        [ArchetypeMixin(Replication.ServerAuthoritative)]
        public readonly partial struct Curse
        {
            [Predictable]
            public partial bool Active { get; set; }

            public partial int Turns { get; set; }
        }

        [Archetype(Replication = Replication.ServerAuthoritative)]
        [Include(typeof(Curse), "Curse")]
        public readonly partial struct Victim
        {
            public partial int Name { get; set; }
        }

        [ArchetypeMixin(Replication.ServerAuthoritative)]
        [Extends(typeof(Victim), "Hex")]
        public readonly partial struct Hex
        {
            [Predictable]
            public partial int Power { get; set; }
        }
        """;

    private const string Calls =
        """
        namespace Mod;

        public static class Calls
        {
            public static void Own(Curse curse) => curse.PredictActive(true);

            public static void Included(Victim victim) => victim.PredictCurseActive(true);

            public static void Extended(Victim victim) => victim.PredictHexPower(3);

            public static void OnTheView(VictimView view) => view.PredictHexPower(3);

            public static void OnTheMixin(Hex hex) => hex.PredictPower(3);
        }
        """;

    private static readonly string[] Members = ["PredictActive", "PredictCurseActive", "PredictHexPower", "PredictHexPower", "PredictPower"];

    private SourceGeneratorTestHelper.GeneratorRunResult Project(
        string name,
        string kind,
        string source,
        string? clientCompanion = null,
        MetadataReference[]? references = null,
        bool client = true,
        bool server = true,
        string? serverCompanion = null)
    {
        var properties = new Dictionary<string, string> { ["build_property.SdkRuntime"] = kind };

        if (clientCompanion is not null)
            properties["build_property.SdkClientCompanion"] = clientCompanion;

        if (serverCompanion is not null)
            properties["build_property.SdkServerCompanion"] = serverCompanion;

        return SourceGeneratorTestHelper.RunGenerators(
            [($"{name}.cs", source)],
            [new ArchetypeGenerator(), new ArchetypeMixinGenerator(), new SideMembersGenerator()],
            output,
            Sdk,
            assemblyName: name,
            buildProperties: properties,
            alsoReferenceMetadata: references,
            withoutReferences: [.. new[] { client ? null : ClientHalf, server ? null : ServerHalf }.OfType<string>()]);
    }

    private SourceGeneratorTestHelper.GeneratorRunResult Shared(string name = "Mod.Common", string shapes = Shapes, string? clientCompanion = null)
        => Project(name, "Common", shapes, clientCompanion, client: false, server: false);

    private static MetadataReference Image(SourceGeneratorTestHelper.GeneratorRunResult run)
    {
        using var image = new MemoryStream();
        var emitted = run.OutputCompilation.Emit(image, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));

        return MetadataReference.CreateFromImage(image.ToArray());
    }

    /// <summary>What the analyzer reports over the project, in source order.</summary>
    private static Diagnostic[] Reported(SourceGeneratorTestHelper.GeneratorRunResult run, string kind)
        => [.. SourceGeneratorTestHelper.Analyze(
                run.OutputCompilation,
                new SideMemberUseAnalyzer(),
                new Dictionary<string, string> { ["build_property.SdkRuntime"] = kind })
            .Where(d => d.Id == "READYM060")
            .OrderBy(d => d.Location.SourceSpan.Start)];

    /// <summary>Each report is an error at the very place the compiler says the member is not there.</summary>
    private static void AssertBesideTheCompiler(SourceGeneratorTestHelper.GeneratorRunResult run, Diagnostic[] reported)
    {
        var missing = run.OutputDiagnostics.Where(d => d.Id == "CS1061").Select(d => d.Location).ToList();

        Assert.All(reported, diagnostic =>
        {
            Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
            Assert.Contains(diagnostic.Location, missing);
        });
    }

    // -- the four cases --------------------------------------------------------------------------------------------

    [Fact]
    public void On_a_side_without_a_client_it_says_only_a_client_predicts()
    {
        var shared = Image(Shared());
        var run = Project("Mod.Server", "Server", Calls, references: [shared], client: false);

        var reported = Reported(run, "Server");

        Assert.Equal(
            Members.Select(member => $"'{member}' is a client-only member: only a client predicts"),
            reported.Select(d => d.GetMessage()));
        AssertBesideTheCompiler(run, reported);
    }

    /// <summary>The shared project is for no side either: its own shapes have no guess in it.</summary>
    [Fact]
    public void In_the_shared_project_it_says_only_a_client_predicts()
    {
        var run = Shared(shapes: Shapes + "\nnamespace Mod { public static class Use { public static void Run(Curse curse) => curse.PredictActive(true); } }");

        var reported = Assert.Single(Reported(run, "Common"));

        Assert.Equal("'PredictActive' is a client-only member: only a client predicts", reported.GetMessage());
        AssertBesideTheCompiler(run, [reported]);
    }

    [Fact]
    public void A_shared_assembly_that_names_no_companion_is_told_to_name_one()
    {
        var shared = Image(Shared("Mod.Shared"));
        var run = Project("Mod.Client", "Client", Calls, references: [shared], server: false);

        var reported = Reported(run, "Client");

        Assert.Equal(
            Members.Select(member => $"'{member}' is generated by a client companion, and Mod.Shared names none: set SdkClientCompanion in Mod.Shared"),
            reported.Select(d => d.GetMessage()));
        AssertBesideTheCompiler(run, reported);
    }

    /// <summary>A shared assembly that names only its server companion has not switched its client side off.</summary>
    [Fact]
    public void A_client_side_that_is_not_named_is_told_to_name_one_rather_than_said_to_be_None()
    {
        var shared = Image(Project("Mod.Shared", "Common", Shapes, client: false, server: false, serverCompanion: "Mod.Server"));
        var run = Project("Mod.Client", "Client", Calls, references: [shared], server: false);

        var reported = Reported(run, "Client");

        Assert.Equal(
            Members.Select(member => $"'{member}' is generated by a client companion, and Mod.Shared names none: set SdkClientCompanion in Mod.Shared"),
            reported.Select(d => d.GetMessage()));
    }

    [Fact]
    public void A_shared_assembly_that_switches_its_client_companion_off_says_so()
    {
        var shared = Image(Shared(clientCompanion: "None"));
        var run = Project("Mod.Client", "Client", Calls, references: [shared], server: false);

        var reported = Reported(run, "Client");

        Assert.Equal(
            Members.Select(member => $"'{member}' is a client-only member, and Mod.Common has no client companion (SdkClientCompanion is None)"),
            reported.Select(d => d.GetMessage()));
        AssertBesideTheCompiler(run, reported);
    }

    [Fact]
    public void A_companion_that_is_not_referenced_is_named_for_the_project_to_reference()
    {
        var shared = Image(Shared());
        var run = Project("Mod.Other", "Client", Calls, references: [shared], server: false);

        var reported = Reported(run, "Client");

        Assert.Equal(
            Members.Select(member => $"'{member}' is generated by Mod.Client, the client companion of Mod.Common: reference Mod.Client"),
            reported.Select(d => d.GetMessage()));
        AssertBesideTheCompiler(run, reported);
    }

    /// <summary>
    /// An included value is generated by the companion of the assembly that declares the including shape, which is the
    /// one the message names, not the mixin's.
    /// </summary>
    [Fact]
    public void An_included_member_names_the_companion_of_the_including_shape()
    {
        var a = Image(Shared("Mod.A", Shapes.Replace("namespace Mod;", "namespace ModA;"), clientCompanion: "Mod.A.Client"));
        var aClient = Image(Project("Mod.A.Client", "Client", "namespace ModA; public static class Nothing { }", references: [a], server: false));
        var b = Image(Project(
            "Mod.B",
            "Common",
            """
            using ReadyM.SDK.Attributes;

            namespace ModB;

            [Archetype(Replication = Replication.ServerAuthoritative)]
            [Include(typeof(ModA.Curse), "Curse")]
            public readonly partial struct Patient
            {
                public partial int Age { get; set; }
            }
            """,
            clientCompanion: "Mod.B.Client",
            references: [a],
            client: false,
            server: false));

        var run = Project(
            "Mod.Other",
            "Client",
            """
            namespace ModB;

            public static class Calls
            {
                public static void Included(Patient patient) => patient.PredictCurseActive(true);

                public static void Own(ModA.Curse curse) => curse.PredictActive(true);
            }
            """,
            references: [a, aClient, b],
            server: false);

        var reported = Reported(run, "Client");

        // The mixin's own guess is there, from Mod.A.Client, but in namespace ModA, which this file does not import.
        Assert.Equal(
            [
                "'PredictCurseActive' is generated by Mod.B.Client, the client companion of Mod.B: reference Mod.B.Client",
                "'PredictActive' is generated in namespace 'ModA', which is not imported here: add 'using ModA;'"
            ],
            reported.Select(d => d.GetMessage()));
        AssertBesideTheCompiler(run, reported);
    }

    /// <summary>
    /// A shape of a referenced project for the client has its guess generated there, beside it: nothing is said about a
    /// companion, only the namespace when it is not imported.
    /// </summary>
    [Fact]
    public void A_shape_of_a_referenced_client_project_needs_only_its_namespace()
    {
        var sided = Image(Project("Mod.Shapes.Client", "Client", Shapes, server: false));

        var missing = Project(
            "Mod.Other",
            "Client",
            "namespace Other; public static class Calls { public static void Own(Mod.Curse curse) => curse.PredictActive(true); }",
            references: [sided],
            server: false);

        var reported = Assert.Single(Reported(missing, "Client"));

        Assert.Equal("'PredictActive' is generated in namespace 'Mod', which is not imported here: add 'using Mod;'", reported.GetMessage());
        AssertBesideTheCompiler(missing, [reported]);

        var bound = Project(
            "Mod.Other",
            "Client",
            "using Mod; namespace Other; public static class Calls { public static void Own(Curse curse) => curse.PredictActive(true); }",
            references: [sided],
            server: false);

        Assert.Empty(Reported(bound, "Client"));
        Assert.DoesNotContain(bound.OutputDiagnostics, d => d.Severity == DiagnosticSeverity.Error);
    }

    /// <summary>A shape declared in a project for the server has no guess anywhere: a client calling one is told so.</summary>
    [Fact]
    public void A_shape_of_a_referenced_server_project_says_it_is_the_servers()
    {
        var server = Image(Project("Mod.Shapes.Server", "Server", Shapes, client: false));
        var run = Project(
            "Mod.Client",
            "Client",
            "namespace Mod; public static class Calls { public static void Own(Curse curse) => curse.PredictActive(true); }",
            references: [server]);

        var reported = Assert.Single(Reported(run, "Client"));

        Assert.Equal(
            "'PredictActive' is a client-only member, and Mod.Shapes.Server, where 'Curse' is declared, is a project for "
            + "the server: declare the shape in a shared project",
            reported.GetMessage());
        AssertBesideTheCompiler(run, [reported]);
    }

    /// <summary>
    /// The class of the members is in scope, so a call that still does not bind fails for another reason (here, a second
    /// class of the same name with the same guess), and nothing is said about importing it. The global namespace is
    /// covered by READYM063's test: a replicated shape, which a guess needs, does not generate in the global namespace.
    /// </summary>
    [Fact]
    public void A_member_whose_class_is_in_scope_is_not_said_to_need_an_import()
    {
        const string ns = "Mod";
        var shared = Image(Shared());
        var companion = Image(Project("Mod.Client", "Client", "public static class Nothing { }", references: [shared], server: false));
        var open = $"namespace {ns} {{";
        const string close = "}";
        var extra = Image(Project(
            "Mod.Extra",
            "Common",
            $"{open} public static class CurseClientMembers {{ public static void PredictActive(this in Curse curse, bool value) {{ }} }} {close}",
            references: [shared],
            client: false,
            server: false));

        var run = Project(
            "Mod.Client2",
            "Client",
            $"{open} public static class Calls {{ public static void Own(Curse curse) => curse.PredictActive(true); }} {close}",
            references: [shared, companion, extra],
            server: false);

        Assert.Contains(run.OutputDiagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain(Reported(run, "Client"), d => d.GetMessage().Contains("not imported"));
    }

    /// <summary>A member a mixin of another assembly puts on an archetype is generated by the companion of the mixin's assembly.</summary>
    [Fact]
    public void An_extended_member_names_the_companion_of_the_mixins_assembly()
    {
        var a = Image(Project(
            "Mod.A",
            "Common",
            """
            using ReadyM.SDK.Attributes;

            namespace ModA;

            [Archetype(Replication = Replication.ServerAuthoritative)]
            public readonly partial struct Target
            {
                public partial int Name { get; set; }
            }
            """,
            clientCompanion: "Mod.A.Client",
            client: false,
            server: false));
        var b = Image(Project(
            "Mod.B",
            "Common",
            """
            using ReadyM.SDK.Attributes;

            namespace ModB;

            [ArchetypeMixin(Replication.ServerAuthoritative)]
            [Extends(typeof(ModA.Target), "Hex")]
            public readonly partial struct Hex
            {
                [Predictable]
                public partial int Power { get; set; }
            }
            """,
            clientCompanion: "Mod.B.Client",
            references: [a],
            client: false,
            server: false));

        var run = Project(
            "Mod.Other",
            "Client",
            """
            namespace ModA;

            public static class Calls
            {
                public static void Extended(Target target) => target.PredictHexPower(3);

                public static void OnTheView(TargetView view) => view.PredictHexPower(3);
            }
            """,
            references: [a, b],
            server: false);

        var reported = Reported(run, "Client");

        Assert.Equal(
            ["'PredictHexPower' is generated by Mod.B.Client, the client companion of Mod.B: reference Mod.B.Client",
             "'PredictHexPower' is generated by Mod.B.Client, the client companion of Mod.B: reference Mod.B.Client"],
            reported.Select(d => d.GetMessage()));
        AssertBesideTheCompiler(run, reported);
    }

    /// <summary><c>x?.Member</c> is the same access, and is said again the same way.</summary>
    [Fact]
    public void A_conditional_access_is_inspected_too()
    {
        var shared = Image(Shared());
        var run = Project(
            "Mod.Server",
            "Server",
            "namespace Mod; public static class Calls { public static void Own(Curse? curse) => curse?.PredictActive(true); }",
            references: [shared],
            client: false);

        var reported = Assert.Single(Reported(run, "Server"));

        Assert.Equal("'PredictActive' is a client-only member: only a client predicts", reported.GetMessage());
        AssertBesideTheCompiler(run, [reported]);
    }

    // -- nothing to say ----------------------------------------------------------------------------------------------

    /// <summary>
    /// A name a shape has on one receiver is no member of another: a mixin's own guess is not on the archetype it extends
    /// or on that archetype's view, and what it puts on the archetype is not on the mixin. The compiler's error stands alone.
    /// </summary>
    [Fact]
    public void Nothing_is_reported_for_a_side_member_of_another_receiver()
    {
        var shared = Image(Shared());
        var run = Project(
            "Mod.Other",
            "Client",
            """
            namespace Mod;

            public static class Calls
            {
                public static void OnTheMixin(Hex hex) => hex.PredictHexPower(3);

                public static void OnTheArchetype(Victim victim) => victim.PredictPower(3);

                public static void OnTheView(VictimView view) => view.PredictPower(3);

                public static void Real(Victim victim, VictimView view, Hex hex)
                {
                    victim.PredictHexPower(3);
                    view.PredictHexPower(3);
                    hex.PredictPower(3);
                }
            }
            """,
            references: [shared],
            server: false);

        var reported = Reported(run, "Client");

        Assert.Equal(6, run.OutputDiagnostics.Count(d => d.Id == "CS1061"));
        Assert.Equal(
            ["'PredictHexPower' is generated by Mod.Client, the client companion of Mod.Common: reference Mod.Client",
             "'PredictHexPower' is generated by Mod.Client, the client companion of Mod.Common: reference Mod.Client",
             "'PredictPower' is generated by Mod.Client, the client companion of Mod.Common: reference Mod.Client"],
            reported.Select(d => d.GetMessage()));
        AssertBesideTheCompiler(run, reported);
    }

    [Fact]
    public void Nothing_is_reported_for_a_call_that_binds()
    {
        var shared = Image(Shared());
        var run = Project("Mod.Client", "Client", Calls, references: [shared], server: false);

        Assert.Empty(run.OutputDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Empty(Reported(run, "Client"));
    }

    /// <summary>A name the compiler cannot find that is no side member of the shape is the compiler's alone to report.</summary>
    [Fact]
    public void Nothing_is_reported_for_an_unbound_member_that_is_no_side_member()
    {
        var shared = Image(Shared());
        var run = Project(
            "Mod.Server",
            "Server",
            """
            namespace Mod;

            public static class Calls
            {
                public static void NotPredictable(Curse curse) => curse.PredictTurns(1);

                public static void Unknown(Curse curse) => curse.Bogus();

                public static void NotOnTheMixin(Curse curse) => curse.PredictHexPower(3);
            }
            """,
            references: [shared],
            client: false);

        Assert.Equal(3, run.OutputDiagnostics.Count(d => d.Id == "CS1061"));
        Assert.Empty(Reported(run, "Server"));
    }

    [Fact]
    public void Nothing_is_reported_for_a_member_off_a_type_that_is_no_shape()
    {
        var run = Project(
            "Mod.Server",
            "Server",
            "namespace Mod; public struct Plain { } public static class Calls { public static void Run(Plain plain) => plain.PredictActive(true); }",
            client: false);

        Assert.Single(run.OutputDiagnostics, d => d.Id == "CS1061");
        Assert.Empty(Reported(run, "Server"));
    }

    [Fact]
    public void The_rule_is_an_error_named_READYM060()
    {
        var rule = Assert.Single(new SideMemberUseAnalyzer().SupportedDiagnostics);

        Assert.Equal("READYM060", rule.Id);
        Assert.Equal(DiagnosticSeverity.Error, rule.DefaultSeverity);
    }
}
