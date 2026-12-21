using System.Reflection;
using Microsoft.CodeAnalysis;
using ReadyM.Api.Generators.Analyzers;
using ReadyM.Api.Generators.Archetypes;
using Xunit;

namespace ReadyM.Api.Generators.Tests.Analyzers;

/// <summary>
/// READYM063: a plain foreach over a query that has no walk by view does not compile, and is said again as why and what
/// to write, at the place the compiler reports it. A plain foreach never falls back to the walk by entity.
/// </summary>
public class QueryWalkAnalyzerTests(ITestOutputHelper output)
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

    private const string Shapes =
        """
        using ReadyM.SDK.Attributes;

        namespace Mod;

        [ArchetypeMixin(Replication.None)]
        public readonly partial struct Curse
        {
            public partial int Turns { get; set; }
        }

        [ArchetypeMixin(Replication.None)]
        public readonly partial struct Hex
        {
            public partial int Power { get; set; }
        }
        """;

    private SourceGeneratorTestHelper.GeneratorRunResult Project(
        string name,
        string kind,
        string source,
        MetadataReference[]? references = null,
        bool client = true,
        bool server = true,
        string? clientCompanion = null,
        string? serverCompanion = null)
    {
        var properties = new Dictionary<string, string> { ["build_property.SdkRuntime"] = kind };

        if (clientCompanion is not null)
            properties["build_property.SdkClientCompanion"] = clientCompanion;

        if (serverCompanion is not null)
            properties["build_property.SdkServerCompanion"] = serverCompanion;

        return SourceGeneratorTestHelper.RunGenerators(
            [($"{name}.cs", source)],
            [new ArchetypeGenerator(), new ArchetypeMixinGenerator(), new SideMembersGenerator(), new ChunkCombinationGenerator()],
            output,
            Sdk,
            assemblyName: name,
            buildProperties: properties,
            alsoReferenceMetadata: references,
            withoutReferences: [.. new[] { client ? null : ClientHalf, server ? null : ServerHalf }.OfType<string>()]);
    }

    private MetadataReference Shared(string name = "Mod.Common", string? clientCompanion = null)
        => Image(Project(name, "Common", Shapes, client: false, server: false, clientCompanion: clientCompanion));

    private static MetadataReference Image(SourceGeneratorTestHelper.GeneratorRunResult run)
    {
        using var image = new MemoryStream();
        var emitted = run.OutputCompilation.Emit(image, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));

        return MetadataReference.CreateFromImage(image.ToArray());
    }

    /// <summary>A client mod's method holding the client's IEntities, named 'entities'.</summary>
    private static string Use(string body, string half = "Client")
        => $$"""
             using ReadyM.SDK.Archetypes;

             namespace Mod;

             public static class Use
             {
                 public static void Run(ReadyM.SDK.{{half}}.Entities.IEntities entities)
                 {
             {{body}}
                 }

                 public static void Walk<T>(ReadyM.SDK.{{half}}.Entities.EntityQuery<T> query) where T : struct, IArchetypeQueryable
                 {
                     foreach (var _ in query.Entities()) { }
                 }
             }
             """;

    /// <summary>What the analyzer reports, each checked to sit where the compiler reports CS1579.</summary>
    private static string[] Reported(SourceGeneratorTestHelper.GeneratorRunResult run, string kind)
    {
        var reported = SourceGeneratorTestHelper.Analyze(
                run.OutputCompilation,
                new QueryWalkAnalyzer(),
                new Dictionary<string, string> { ["build_property.SdkRuntime"] = kind })
            .Where(d => d.Id == "READYM063")
            .OrderBy(d => d.Location.SourceSpan.Start)
            .ToArray();

        var unbound = run.OutputDiagnostics.Where(d => d.Id == "CS1579").Select(d => d.Location).ToList();

        Assert.All(reported, diagnostic =>
        {
            Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
            Assert.Contains(diagnostic.Location, unbound);
        });

        Assert.Equal(unbound.Count, reported.Length);

        return [.. reported.Select(d => d.GetMessage())];
    }

    // -- loops that bind -------------------------------------------------------------------------------------------

    [Fact]
    public void A_loop_that_binds_is_not_reported()
    {
        var run = Project("Mod.Client", "Client", Use("""
                    foreach (var curse in entities.Query<Curse>())
                        _ = curse.Turns;

                    foreach (var curse in entities.Query<Curse>().Entities())
                        _ = curse.Turns;

                    foreach (var (curse, hex) in entities.Query<Curse, Hex>())
                        _ = curse.Turns + hex.Power;
            """), references: [Shared()], server: false);

        Assert.Empty(run.OutputDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Empty(Reported(run, "Client"));
    }

    // -- no view ---------------------------------------------------------------------------------------------------

    [Fact]
    public void A_query_over_a_type_parameter_has_no_walk_by_view()
    {
        var run = Project("Mod.Client", "Client", Use("""
                    Generic<Curse>(entities);
                }

                public static void Generic<T>(ReadyM.SDK.Client.Entities.IEntities entities) where T : struct, IArchetypeQueryable
                {
                    foreach (var _ in entities.Query<T>()) { }
            """), references: [Shared()], server: false);

        Assert.Equal(
            ["'T' has no view, so the query has no walk by view: write '.Entities()' to walk it by entity, or name the shape"],
            Reported(run, "Client"));
    }

    [Theory]
    [InlineData("Client", "Mod.Client")]
    [InlineData("Server", "Mod.Serverside")]
    public void A_scoped_query_has_no_walk_by_view(string half, string name)
    {
        var run = Project(name, half, Use("""
                    foreach (var _ in entities.Query<Curse>().InScope(default)) { }

                    foreach (var (_, _) in entities.Query<Curse, Hex>().InScope(default)) { }
            """, half), references: [Shared()], client: half == "Client", server: half == "Server");

        Assert.Equal(
            [
                "A scoped query has no walk by view, as a scope's entities lie scattered over the chunks: write '.Entities()' to walk it by entity",
                "A scoped query has no walk by view, as a scope's entities lie scattered over the chunks: write '.Entities()' to walk it by entity"
            ],
            Reported(run, half));
    }

    // -- several shapes --------------------------------------------------------------------------------------------

    /// <summary>
    /// A combination's walk is generated where the project writes <c>.Query&lt;A, B&gt;()</c>; a loop over a query of a
    /// combination it never queries that way binds nothing, and never the walk by entity.
    /// </summary>
    [Fact]
    public void A_combination_the_project_never_queries_has_no_walk_by_view()
    {
        var run = Project("Mod.Client", "Client", Use("""
                }

                public static void Stored(ReadyM.SDK.Client.Entities.EntityQuery<Curse, Hex> query)
                {
                    foreach (var (curse, hex) in query) { }
            """), references: [Shared()], server: false);

        Assert.Equal(
            ["A query over several shapes is walked by view through a walk generated where '.Query<Curse, Hex>()' is "
             + "written in this project, and it is not: loop over '.Query<Curse, Hex>()' itself, or write '.Entities()' "
             + "to walk it by entity"],
            Reported(run, "Client"));
    }

    // -- the companion cases ---------------------------------------------------------------------------------------

    [Fact]
    public void A_shared_assembly_that_names_no_companion_is_told_to_name_one()
    {
        var run = Project("Mod.Client", "Client", Use("        foreach (var _ in entities.Query<Curse>()) { }"),
            references: [Shared("Mod.Shared")], server: false);

        Assert.Equal(
            ["The walk by view of 'Curse' on the client is generated by a client companion, and Mod.Shared names none: "
             + "set SdkClientCompanion in Mod.Shared"],
            Reported(run, "Client"));
    }

    [Fact]
    public void A_side_switched_off_says_to_walk_by_entity()
    {
        var run = Project("Mod.Client", "Client", Use("        foreach (var _ in entities.Query<Curse>()) { }"),
            references: [Shared(clientCompanion: "None")], server: false);

        Assert.Equal(
            ["The walk by view of 'Curse' on the client is generated by a client companion, and Mod.Common has none "
             + "(SdkClientCompanion is None): write '.Entities()' to walk it by entity"],
            Reported(run, "Client"));
    }

    [Fact]
    public void A_companion_that_is_not_referenced_is_named()
    {
        var run = Project("Mod.Other", "Client", Use("        foreach (var _ in entities.Query<Curse>()) { }"),
            references: [Shared()], server: false);

        Assert.Equal(
            ["The walk by view of 'Curse' on the client is generated by Mod.Client, the client companion of Mod.Common: "
             + "reference Mod.Client"],
            Reported(run, "Client"));
    }

    // -- generated, but not in scope ------------------------------------------------------------------------------

    /// <summary>The shapes in a namespace of their own, so a loop elsewhere has to import it.</summary>
    private static readonly string NestedShapes = Shapes.Replace("namespace Mod;", "namespace Mod.Shapes;");

    private static string Loop(string ns, string usings = "")
        => $$"""
             {{usings}}
             namespace {{ns}};

             public static class Use
             {
                 public static void Run(ReadyM.SDK.Client.Entities.IEntities entities)
                 {
                     foreach (var curse in entities.Query<Mod.Shapes.Curse>())
                         _ = curse.Turns;
                 }
             }
             """;

    private const string NotImported =
        "The walk by view of 'Curse' on the client is in namespace 'Mod.Shapes', which is not imported here: add "
        + "'using Mod.Shapes;', or write '.Entities()' to walk it by entity";

    [Theory]
    [InlineData("Other")]
    [InlineData("Mod")]
    public void A_walk_whose_namespace_is_not_imported_says_to_import_it(string ns)
    {
        var shared = Image(Project("Mod.Common", "Common", NestedShapes, client: false, server: false));
        var run = Project("Mod.Client", "Client", Loop(ns), references: [shared], server: false);

        Assert.Equal([NotImported], Reported(run, "Client"));
    }

    [Theory]
    [InlineData("Mod.Shapes.Inner", "")]
    [InlineData("Other", "using Mod.Shapes;")]
    public void A_walk_in_scope_binds(string ns, string usings)
    {
        var shared = Image(Project("Mod.Common", "Common", NestedShapes, client: false, server: false));
        var run = Project("Mod.Client", "Client", Loop(ns, usings), references: [shared], server: false);

        Assert.Empty(run.OutputDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Empty(Reported(run, "Client"));
    }

    /// <summary>
    /// The walk's class is in scope, so a loop that still does not bind fails for another reason (here, a second class
    /// of the same name with the same walk), and nothing is said about importing it. A shape in the global namespace is
    /// always in scope, so it never gets that message either.
    /// </summary>
    [Theory]
    [InlineData("Mod")]
    [InlineData("")]
    public void A_walk_whose_class_is_in_scope_is_not_said_to_need_an_import(string ns)
    {
        var shapes = ns.Length == 0 ? Shapes.Replace("namespace Mod;", string.Empty) : Shapes;
        var shared = Image(Project("Mod.Common", "Common", shapes, client: false, server: false));
        var companion = Image(Project("Mod.Client", "Client", "public static class Nothing { }", references: [shared], server: false));
        var open = ns.Length == 0 ? string.Empty : $"namespace {ns} {{";
        var close = ns.Length == 0 ? string.Empty : "}";
        var extra = Image(Project(
            "Mod.Extra",
            "Common",
            $$"""
              {{open}}
              public static class CurseClientMembers
              {
                  public static ReadyM.SDK.Chunks.ChunkQuery<CurseView>.Enumerator GetEnumerator(
                      this ReadyM.SDK.Client.Entities.EntityQuery<Curse> query)
                      => query.Chunks<CurseView>();
              }
              {{close}}
              """,
            references: [shared],
            server: false));

        var run = Project(
            "Mod.Client2",
            "Client",
            $$"""
              {{open}}
              public static class Use
              {
                  public static void Run(ReadyM.SDK.Client.Entities.IEntities entities)
                  {
                      foreach (var _ in entities.Query<Curse>()) { }
                  }
              }
              {{close}}
              """,
            references: [shared, companion, extra],
            server: false);

        Assert.Contains(run.OutputDiagnostics, d => d.Severity == DiagnosticSeverity.Error);

        var reported = SourceGeneratorTestHelper.Analyze(
            run.OutputCompilation,
            new QueryWalkAnalyzer(),
            new Dictionary<string, string> { ["build_property.SdkRuntime"] = "Client" });

        Assert.DoesNotContain(reported, d => d.GetMessage().Contains("not imported"));
    }

    /// <summary>
    /// A shape of a referenced project for a side has its walk generated there, beside it: it names no companion, and
    /// nothing is said about one.
    /// </summary>
    [Fact]
    public void A_shape_of_a_referenced_sided_project_has_its_walk_there()
    {
        var sided = Image(Project("Mod.Shapes.Client", "Client", NestedShapes, server: false));

        var missing = Project("Mod.Client", "Client", Loop("Other"), references: [sided], server: false);

        Assert.Equal([NotImported], Reported(missing, "Client"));

        var bound = Project("Mod.Client", "Client", Loop("Other", "using Mod.Shapes;"), references: [sided], server: false);

        Assert.Empty(bound.OutputDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Empty(Reported(bound, "Client"));
    }

    /// <summary>A shape declared in a project for the client has no walk on the server's query anywhere.</summary>
    [Fact]
    public void A_shape_of_a_project_for_the_other_side_says_so()
    {
        var sided = Image(Project("Mod.Shapes.Client", "Client", NestedShapes, server: false));
        var run = Project("Mod.Serverside", "Server", Use("        foreach (var _ in entities.Query<Mod.Shapes.Curse>()) { }", "Server"),
            references: [sided]);

        Assert.Equal(
            ["The walk by view of 'Curse' on the server is not there: 'Curse' is declared in Mod.Shapes.Client, a project "
             + "for the client, which generates its walk for that side only: declare it in a shared project, or write "
             + "'.Entities()' to walk it by entity"],
            Reported(run, "Server"));
    }

    /// <summary>
    /// An internal shape is generated for only by a companion the shared assembly gives its internals: a project that
    /// can see the shape while the companion cannot has no walk for it.
    /// </summary>
    [Fact]
    public void An_internal_shape_its_companion_cannot_see_has_no_walk()
    {
        var shared = Image(Project(
            "Mod.Common",
            "Common",
            Shapes
                .Replace(
                    "using ReadyM.SDK.Attributes;",
                    "using ReadyM.SDK.Attributes;\n[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"Mod.Client2\")]")
                .Replace("public readonly partial struct Curse", "internal readonly partial struct Curse"),
            client: false,
            server: false));
        var companion = Image(Project("Mod.Client", "Client", "namespace Mod; public static class Nothing { }", references: [shared], server: false));

        var run = Project("Mod.Client2", "Client", Use("        foreach (var _ in entities.Query<Curse>()) { }"),
            references: [shared, companion], server: false);

        Assert.Equal(
            ["The walk by view of 'Curse' on the client is not generated: 'Curse' is internal to Mod.Common, and its "
             + "companion Mod.Client cannot see it: write '.Entities()' to walk it by entity, or give Mod.Client access "
             + "with InternalsVisibleTo in Mod.Common"],
            Reported(run, "Client"));
    }

    /// <summary>
    /// A shape whose assembly was built without views (its view type is not there) has no walk: written by hand here,
    /// without the generators, which is what such an assembly looks like from outside.
    /// </summary>
    [Fact]
    public void A_shape_of_an_assembly_built_without_views_says_so()
    {
        var bare = SourceGeneratorTestHelper.RunGenerators(
            [("Mod.Bare.cs",
                """
                using ReadyM.SDK.Archetypes;
                using ReadyM.SDK.Attributes;
                using ReadyM.SDK.Entities;

                [assembly: ReadyM.SDK.Attributes.SideCompanions(Client = "Mod.Client")]

                namespace Mod;

                [ArchetypeMixin(Replication.None)]
                public readonly struct Mark : IArchetypeQueryable
                {
                    EntityHandle IEntityShape.Handle => default;

                    EntityHandle IArchetypeQueryable.Handle { get => default; init { } }

                    ComponentSet IArchetypeQueryable.Components => default;
                }
                """)],
            [],
            output,
            Sdk,
            assemblyName: "Mod.Bare",
            withoutReferences: [ClientHalf, ServerHalf]);

        var run = Project("Mod.Client", "Client", Use("        foreach (var _ in entities.Query<Mark>()) { }"),
            references: [Image(bare)], server: false);

        Assert.Equal(
            ["'Mark' has no view, as Mod.Bare was built for a target without views: write '.Entities()' to walk it by entity"],
            Reported(run, "Client"));
    }

    /// <summary>A project for the server that loops over the client's query: the client's walk is not generated there.</summary>
    [Fact]
    public void A_query_of_the_side_the_project_is_not_for_says_so()
    {
        var run = Project("Mod.Serverside", "Server", Use("        foreach (var _ in entities.Query<Curse>()) { }"),
            references: [Shared()]);

        Assert.Equal(
            ["The walk by view of 'Curse' on the client is generated in a project for the client, and this project has "
             + "no client side (SdkRuntime is 'Server'): write '.Entities()' to walk it by entity"],
            Reported(run, "Server"));
    }
}
