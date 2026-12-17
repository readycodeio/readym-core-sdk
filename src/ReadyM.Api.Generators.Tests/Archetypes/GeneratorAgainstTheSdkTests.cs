using System.Reflection;
using Microsoft.CodeAnalysis;
using ReadyM.Api.Generators.Archetypes;
using Xunit;

namespace ReadyM.Api.Generators.Tests.Archetypes;

/// <summary>
/// The archetype generators run against the SDK itself, rather than against stand-ins.
/// </summary>
/// <remarks>
/// Every other test here declares its own attributes, so the generator matches them whatever the
/// real ones are called. That is the gap this closes: the generator names the SDK's attributes and
/// types as strings, and when the SDK moved them the generator matched nothing and emitted nothing
/// for an entire compilation, with no diagnostic and a green suite. Only a compilation that
/// references the real assemblies can notice. Twice now a rename has cost an afternoon.
/// </remarks>
public class GeneratorAgainstTheSdkTests(ITestOutputHelper output)
{
    /// <summary>The assemblies a mod is compiled against, both halves, as a test host sees them.</summary>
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

        [ArchetypeMixin(Replication.None)]
        public readonly partial struct Named
        {
            public partial string Label { get; set; }
        }

        [ArchetypeMixin(Replication.None)]
        public readonly partial struct Speed
        {
            public partial float Pace { get; set; }
        }

        [ArchetypeMixin(Replication.None)]
        public readonly partial struct Wealth
        {
            public partial int Gold { get; set; }
        }

        [ArchetypeMixin(Replication.None)]
        public readonly partial struct Mood
        {
            public partial float Spirit { get; set; }
        }

        [Archetype(Networked = false)]
        [Include(typeof(Position))]
        [Include(typeof(Vitals))]
        [Include(typeof(Named))]
        [Include(typeof(Speed))]
        [Include(typeof(Wealth))]
        [Include(typeof(Mood))]
        public readonly partial struct Npc
        {
            public partial int Faction { get; set; }
        }
        """;

    private SourceGeneratorTestHelper.GeneratorRunResult Run(string source = Declarations)
        => SourceGeneratorTestHelper.RunGenerators(
            [("Declarations.cs", source)],
            [new ArchetypeGenerator(), new ArchetypeMixinGenerator(), new ChunkCombinationGenerator()],
            output,
            Sdk);

    /// <summary>
    /// Nothing at all is what a name drifting looks like, so it is worth its own assertion: the
    /// message then says the generator matched nothing rather than that some member is missing.
    /// </summary>
    [Fact]
    public void The_generators_emit_for_declarations_written_against_the_real_attributes()
    {
        var result = Run();

        // Unimplemented partial members are what the generator is about to supply, so before it runs
        // they are the one expected error. Anything else means the declarations missed the SDK.
        AssertNoErrors(
            result.InputDiagnostics.Where(diagnostic => diagnostic.Id != "CS9248"),
            "the declarations do not compile against the SDK");

        Assert.NotEmpty(result.GeneratedSyntaxTrees);
    }

    [Theory]
    [InlineData("PositionComponent")]
    [InlineData("PositionAccessors")]
    [InlineData("NpcComponent")]
    [InlineData("NpcAccessors")]
    [InlineData("NpcArchetypeMarker")]
    public void Each_part_of_a_shape_is_generated(string expected)
        => Assert.Contains(expected, Generated(Run()));

    /// <summary>
    /// What guards the type names the generators write into their output. They are strings, so a
    /// rename in the SDK leaves them pointing at nothing, and only compiling the result notices.
    /// </summary>
    [Fact]
    public void The_generated_code_compiles_against_the_real_sdk()
    {
        var result = Run();

        AssertNoErrors(result.OutputDiagnostics, "the generated code does not compile against the SDK");
    }

    // -- the chunk fast path ----------------------------------------------------------------------

    /// <summary>
    /// A shape always gets a view. Asserting it exists is what makes a generator that emits nothing loud.
    /// </summary>
    [Theory]
    [InlineData("NpcView")]
    [InlineData("PositionView")]
    public void A_shape_in_scope_of_the_chunk_types_gets_a_view(string expected)
        => Assert.Contains(expected, Generated(Run()));

    /// <summary>
    /// A loop written the way a mod writes one, compiled. It binds a generated GetEnumerator, so it
    /// fails if the binding was not emitted for the half the query came from.
    /// </summary>
    [Theory]
    [InlineData("Server", "entities.Query<Npc>()", "npc", "_ = npc.X;")]
    [InlineData("Server", "entities.Query<Position, Vitals>()", "(position, vitals)", "_ = position.X + vitals.Hp;")]
    [InlineData("Server", "entities.Query<Position, Vitals, Named, Speed, Wealth, Mood>()",
        "(position, vitals, named, speed, wealth, mood)",
        "_ = position.X + vitals.Hp + named.Label.Length + speed.Pace + wealth.Gold + mood.Spirit;")]
    [InlineData("Client", "entities.Query<Npc>()", "npc", "_ = npc.X;")]
    [InlineData("Client", "entities.Query<Position, Vitals>()", "(position, vitals)", "_ = position.X + vitals.Hp;")]
    [InlineData("Client", "entities.Query<Position, Vitals, Named, Speed, Wealth, Mood>()",
        "(position, vitals, named, speed, wealth, mood)",
        "_ = position.X + vitals.Hp + named.Label.Length + speed.Pace + wealth.Gold + mood.Spirit;")]
    public void A_query_a_mod_would_write_compiles(string half, string query, string binding, string body)
    {
        var loop =
            $$"""
              namespace Mod;

              public static class Use
              {
                  public static void Run(ReadyM.SDK.{{half}}.Entities.IEntities entities)
                  {
                      foreach (var {{binding}} in {{query}})
                          {{body}}
                  }
              }
              """;

        var result = SourceGeneratorTestHelper.RunGenerators(
            [("Declarations.cs", Declarations), ("Use.cs", loop)],
            [new ArchetypeGenerator(), new ArchetypeMixinGenerator(), new ChunkCombinationGenerator()],
            output,
            Sdk);

        AssertNoErrors(result.OutputDiagnostics, "the query does not compile");
    }

    /// <summary>
    /// Taking entities out of a chunk loop to act on afterwards, which is the one thing a view
    /// cannot do by itself: it is a ref struct, so it cannot be put in a list.
    /// </summary>
    /// <remarks>
    /// Written the way a mod writes it, and compiled, because the whole point of Keep is that the
    /// call site stays short. Collecting used to mean naming the shape a second time through the
    /// handle, which reads as a cast rather than as taking something out of the loop.
    /// </remarks>
    [Theory]
    [InlineData("Server", "entities.Query<Npc>()", "Npc")]
    [InlineData("Client", "entities.Query<Npc>()", "Npc")]
    [InlineData("Server", "entities.Query<Position>()", "Position")]
    [InlineData("Client", "entities.Query<Position>()", "Position")]
    public void A_view_keeps_an_entity_past_the_loop(string half, string query, string shape)
    {
        var loop =
            $$"""
              using System.Collections.Generic;

              namespace Mod;

              public static class Use
              {
                  public static List<{{shape}}> Run(ReadyM.SDK.{{half}}.Entities.IEntities entities)
                  {
                      var kept = new List<{{shape}}>();

                      foreach (var found in {{query}})
                          kept.Add(found.Keep());

                      return kept;
                  }
              }
              """;

        var result = SourceGeneratorTestHelper.RunGenerators(
            [("Declarations.cs", Declarations), ("Use.cs", loop)],
            [new ArchetypeGenerator(), new ArchetypeMixinGenerator(), new ChunkCombinationGenerator()],
            output,
            Sdk);

        AssertNoErrors(result.OutputDiagnostics, "keeping an entity past the loop does not compile");
    }

    /// <summary>Every view, and each one keeps its own shape rather than some base of it.</summary>
    /// <remarks>An archetype and a mixin both get a view, so both are asked for here.</remarks>
    [Theory]
    [InlineData("Npc")]
    [InlineData("Position")]
    public void Every_view_keeps_the_shape_it_views(string shape)
        => Assert.Contains($"public global::Mod.{shape} Keep()", Generated(Run()));

    /// <summary>
    /// The shape keeps too, so a loop that hands over the shape rather than a view reads the same.
    /// </summary>
    [Theory]
    [InlineData("Npc")]
    [InlineData("Position")]
    public void A_shape_keeps_as_itself(string shape)
        => Assert.Contains($"public {shape} Keep() => this;", Generated(Run()));

    /// <summary>
    /// A shape asks what else its entity is, so a mod never reaches for the handle underneath to do it.
    /// </summary>
    /// <remarks>A mixin is asked for here as well: an entity found by a mixin index is held as that mixin.</remarks>
    [Theory]
    [InlineData("Npc")]
    [InlineData("Position")]
    public void A_shape_casts_to_another(string shape)
    {
        var section = Run().GeneratedSyntaxTrees
            .Select(tree => tree.GetText().ToString())
            .Single(text => text.Contains($"partial struct {shape} : global::ReadyM.SDK.Archetypes.IArchetype"));

        Assert.Contains("public bool Is<T>() where T : struct, global::ReadyM.SDK.Archetypes.IArchetypeQueryable", section);
        Assert.Contains("public T As<T>() where T : struct, global::ReadyM.SDK.Archetypes.IArchetypeQueryable", section);
        Assert.Contains("public bool TryAs<T>(out T archetype) where T : struct, global::ReadyM.SDK.Archetypes.IArchetypeQueryable", section);
    }

    /// <summary>Collecting out of a loop compiles, whichever way the loop walks the shape.</summary>
    /// <remarks>Both members are asserted above.</remarks>
    [Theory]
    [InlineData("Server", "Npc")]
    [InlineData("Client", "Npc")]
    public void Keeping_compiles_for_a_shape_with_or_without_a_view(string half, string shape)
    {
        var loop =
            $$"""
              using System.Collections.Generic;

              namespace Mod;

              public static class Use
              {
                  public static List<{{shape}}> Run(ReadyM.SDK.{{half}}.Entities.IEntities entities)
                  {
                      var kept = new List<{{shape}}>();

                      foreach (var found in entities.Query<{{shape}}>())
                          kept.Add(found.Keep());

                      return kept;
                  }
              }
              """;

        var result = SourceGeneratorTestHelper.RunGenerators(
            [("Declarations.cs", Declarations), ("Use.cs", loop)],
            [new ArchetypeGenerator(), new ArchetypeMixinGenerator(), new ChunkCombinationGenerator()],
            output,
            Sdk);

        AssertNoErrors(result.OutputDiagnostics, $"keeping a {shape} does not compile");
    }

    private static string Generated(SourceGeneratorTestHelper.GeneratorRunResult result)
        => string.Join("\n", result.GeneratedSyntaxTrees.Select(tree => tree.GetText().ToString()));

    private static void AssertNoErrors(IEnumerable<Diagnostic> diagnostics, string what)
    {
        var errors = diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();

        Assert.True(errors.Length == 0, $"{what}:\n{string.Join("\n", errors.Select(e => e.ToString()))}");
    }

    /// <param name="half">Both, because a mod compiled against either walks by chunk.</param>
    [Theory]
    [InlineData("Server")]
    [InlineData("Client")]
    public void Both_halves_get_a_chunk_binding_for_a_six_shape_query(string half)
    {
        var loop =
            $$"""
              namespace Mod;

              public static class Use
              {
                  public static void Run(ReadyM.SDK.{{half}}.Entities.IEntities entities)
                  {
                      foreach (var (position, vitals, named, speed, wealth, mood)
                               in entities.Query<Position, Vitals, Named, Speed, Wealth, Mood>())
                          _ = position.X;
                  }
              }
              """;

        var result = SourceGeneratorTestHelper.RunGenerators(
            [("Declarations.cs", Declarations), ("Use.cs", loop)],
            [new ArchetypeGenerator(), new ArchetypeMixinGenerator(), new ChunkCombinationGenerator()],
            output,
            Sdk);

        AssertNoErrors(result.OutputDiagnostics, "the six-shape query does not compile");

        Assert.Contains(
            $"this global::ReadyM.SDK.{half}.Entities.EntityQuery<",
            Generated(result));
    }
}
