using System.Reflection;
using Microsoft.CodeAnalysis;
using ReadyM.Api.Generators.Analyzers;
using ReadyM.Api.Generators.Archetypes;
using Xunit;

namespace ReadyM.Api.Generators.Tests.Analyzers;

/// <summary>
/// READYM002, run against the real SDK so the types it recognises are the ones a mod compiles against. Its rule belongs
/// to the walk by view (a plain foreach over a query); a walk by entity (.Entities()) has none of its own.
/// </summary>
/// <remarks>
/// It reads the loop as written, so what it does not catch matters as much as what it does. The cases
/// below fix both: the shapes that must be an error, and the shapes that must be left alone, because
/// an analyzer reporting an error a mod author cannot argue with has to be right.
/// </remarks>
public class StructuralChangeInQueryAnalyzerTests(ITestOutputHelper output)
{
    private static readonly Assembly[] Sdk =
    [
        typeof(SDK.Attributes.ArchetypeAttribute).Assembly,
        typeof(SDK.Chunks.ChunkSlot).Assembly,
        typeof(SDK.Server.Entities.IEntities).Assembly,
        typeof(SDK.Client.Entities.IEntities).Assembly
    ];

    private const string Declarations =
        """
        using ReadyM.SDK.Attributes;

        namespace Mod;

        [ArchetypeMixin(Replication.None)]
        public readonly partial struct Position
        {
            public partial float X { get; set; }
        }

        [ArchetypeMixin(Replication.None)]
        public readonly partial struct Vitals
        {
            public partial int Hp { get; set; }
        }

        [Archetype(Networked = false)]
        [Include(typeof(Position))]
        [Include(typeof(Vitals))]
        public readonly partial struct Npc
        {
            public partial int Faction { get; set; }
        }
        """;

    /// <param name="body">Statements in a method holding a half's IEntities, named 'entities'.</param>
    private Diagnostic[] Report(string body, string half = "Server")
    {
        var use =
            $$"""
              namespace Mod;

              public static class Use
              {
                  public static void Run(ReadyM.SDK.{{half}}.Entities.IEntities entities)
                  {
              {{body}}
                  }
              }
              """;

        var result = SourceGeneratorTestHelper.RunGenerators(
            [("Declarations.cs", Declarations), ("Use.cs", use)],
            [new ArchetypeGenerator(), new ArchetypeMixinGenerator(), new SideMembersGenerator(), new ChunkCombinationGenerator()],
            output,
            Sdk);

        var reported = SourceGeneratorTestHelper.Analyze(
            result.OutputCompilation,
            new StructuralChangeInQueryAnalyzer());

        return [.. reported.Where(diagnostic => diagnostic.Id == "READYM002")];
    }

    private void AssertReported(string body, string half = "Server")
    {
        var reported = Report(body, half);

        Assert.Single(reported);
        Assert.Equal(DiagnosticSeverity.Error, reported[0].Severity);
    }

    // -- what has to be an error ------------------------------------------------------------------

    [Fact]
    public void Creating_inside_a_view_loop_is_an_error()
        => AssertReported("""
                                  foreach (var npc in entities.Query<Npc>())
                                      entities.Create<Npc>();
                          """);

    [Fact]
    public void Creating_inside_a_deconstructing_loop_is_an_error()
        => AssertReported("""
                                  foreach (var (position, vitals) in entities.Query<Position, Vitals>())
                                      entities.Create<Npc>();
                          """);

    [Fact]
    public void Creating_inside_a_nested_view_loop_is_an_error()
        => AssertReported("""
                                  foreach (var npc in entities.Query<Npc>())
                                      foreach (var position in entities.Query<Position>())
                                          entities.Create<Npc>();
                          """);

    /// <summary>The client half is held to the same rule, and the analyzer names neither half specially.</summary>
    [Fact]
    public void The_rule_applies_to_the_client_half_too()
        => AssertReported("""
                                  foreach (var npc in entities.Query<Npc>())
                                      entities.Create<Npc>();
                          """, half: "Client");

    /// <summary>A walk by entity inside a walk by view is still inside the view's scope.</summary>
    [Fact]
    public void Creating_inside_an_entity_walk_inside_a_view_loop_is_an_error()
        => AssertReported("""
                                  foreach (var position in entities.Query<Position>())
                                      foreach (var npc in entities.Query<Npc>().Entities())
                                          entities.Create<Npc>();
                          """);

    /// <summary>The same through a scoped walk, which is a walk by entity.</summary>
    [Fact]
    public void Creating_inside_a_scoped_walk_inside_a_view_loop_is_an_error()
        => AssertReported("""
                                  foreach (var position in entities.Query<Position>())
                                      foreach (var npc in entities.Query<Npc>().InScope(default).Entities())
                                          entities.Create<Npc>();
                          """);

    [Theory]
    [InlineData("Server")]
    [InlineData("Client")]
    public void Creating_inside_a_scoped_view_walk_is_an_error(string half)
    {
        AssertReported("""
                               foreach (var npc in entities.Query<Npc>().InScope(default))
                                   entities.Create<Npc>();
                       """, half);
        AssertReported("""
                               foreach (var (position, vitals) in entities.Query<Position, Vitals>().InScope(default))
                                   entities.Create<Npc>();
                       """, half);
    }

    // -- what has to be left alone ----------------------------------------------------------------

    /// <summary>A walk by entity opens no query scope, so creating inside one is allowed.</summary>
    [Theory]
    [InlineData("Server")]
    [InlineData("Client")]
    public void Creating_inside_an_entity_walk_is_allowed(string half)
        => Assert.Empty(Report("""
                                       foreach (var npc in entities.Query<Npc>().Entities())
                                           entities.Create<Npc>();
                               """, half));

    [Fact]
    public void Creating_inside_a_multi_shape_entity_walk_is_allowed()
        => Assert.Empty(Report("""
                                       foreach (var (position, vitals) in entities.Query<Position, Vitals>().Entities())
                                           entities.Create<Npc>();
                               """));

    [Fact]
    public void Creating_inside_a_scoped_entity_walk_is_allowed()
        => Assert.Empty(Report("""
                                       foreach (var npc in entities.Query<Npc>().InScope(default).Entities())
                                           entities.Create<Npc>();
                               """));

    /// <summary>A walk by view inside a walk by entity opens its own scope, and is reported.</summary>
    [Fact]
    public void Creating_inside_a_view_loop_inside_an_entity_walk_is_an_error()
        => AssertReported("""
                                  foreach (var npc in entities.Query<Npc>().Entities())
                                      foreach (var position in entities.Query<Position>())
                                          entities.Create<Npc>();
                          """);

    /// <summary>After the inner view loop, the entity walk around it has no rule again.</summary>
    [Fact]
    public void Creating_in_an_entity_walk_after_a_view_loop_in_it_is_allowed()
        => Assert.Empty(Report("""
                                       foreach (var npc in entities.Query<Npc>().Entities())
                                       {
                                           foreach (var position in entities.Query<Position>())
                                               _ = position.X;

                                           entities.Create<Npc>();
                                       }
                               """));

    [Fact]
    public void Deleting_inside_a_query_loop_is_allowed()
        => Assert.Empty(Report("""
                                       foreach (var npc in entities.Query<Npc>())
                                           entities.Delete(npc.Handle);
                               """));

    [Fact]
    public void Creating_after_the_loop_is_allowed()
        => Assert.Empty(Report("""
                                       foreach (var npc in entities.Query<Npc>())
                                           _ = npc.Faction;

                                       entities.Create<Npc>();
                               """));

    [Fact]
    public void Creating_inside_a_loop_over_something_that_is_not_a_query_is_allowed()
        => Assert.Empty(Report("""
                                       foreach (var i in new System.Collections.Generic.List<int>())
                                           entities.Create<Npc>();
                               """));

    /// <summary>
    /// The limit, pinned so it stays a decision rather than a surprise: a lambda body may run
    /// anywhere, so reporting it would be a guess. The run-time refusal is what covers this.
    /// </summary>
    [Fact]
    public void Creating_inside_a_lambda_in_the_loop_is_left_to_the_run_time()
        => Assert.Empty(Report("""
                                       foreach (var npc in entities.Query<Npc>())
                                       {
                                           System.Action later = () => entities.Create<Npc>();
                                           later();
                                       }
                               """));
}
