using System.Reflection;
using Microsoft.CodeAnalysis;
using ReadyM.Api.Generators.Analyzers;
using ReadyM.Api.Generators.Archetypes;
using Xunit;

namespace ReadyM.Api.Generators.Tests.Analyzers;

/// <summary>READYM054, run against the real SDK.</summary>
public class WriteAdviceAnalyzerTests(ITestOutputHelper output)
{
    private const string Advice = "use Healing.Heal for more than a small correction";

    private static readonly Assembly[] Sdk =
    [
        typeof(SDK.Attributes.ArchetypeAttribute).Assembly,
        typeof(SDK.Chunks.ChunkSlot).Assembly,
        typeof(SDK.Client.Entities.IEntities).Assembly
    ];

    private const string Declarations =
        $$"""
        using ReadyM.SDK.Attributes;

        namespace Mod;

        [ArchetypeMixin(Replication.OwnershipBased)]
        public readonly partial struct Vitals
        {
            public partial int Hp { get; set; }

            public partial int Stamina { get; set; }
        }

        [Archetype(Networked = false)]
        [Include(typeof(Vitals))]
        [WriteAdvice(nameof(Hero.Hp), "{{Advice}}")]
        public readonly partial struct Hero
        {
            [CreateHandler]
            private void OnCreated() => Hp = 10;
        }

        [Archetype(Networked = false)]
        [Include(typeof(Vitals))]
        public readonly partial struct Npc;
        """;

    /// <param name="body">Statements in a method holding a 'hero' and an 'npc'.</param>
    private Diagnostic[] Report(string body, string runtime = "Server")
    {
        var properties = new Dictionary<string, string> { ["build_property.SdkRuntime"] = runtime };

        var result = SourceGeneratorTestHelper.RunGenerators(
            [("Declarations.cs", Declarations), ("Use.cs", $$"""
                namespace Mod;

                public static class Use
                {
                    public static void Run(Hero hero, Npc npc)
                    {
                {{body}}
                    }
                }
                """)],
            [new ArchetypeGenerator(), new ArchetypeMixinGenerator()],
            output,
            Sdk,
            buildProperties: properties);

        var reported = SourceGeneratorTestHelper.Analyze(result.OutputCompilation, new WriteAdviceAnalyzer(), properties);

        return [.. reported.Where(diagnostic => diagnostic.Id == "READYM054")];
    }

    [Fact]
    public void A_server_write_to_an_advised_property_warns_with_the_advice()
    {
        var reported = Assert.Single(Report("        hero.Hp = 5;"));

        Assert.Equal(DiagnosticSeverity.Warning, reported.Severity);
        Assert.Contains("Hero.Hp", reported.GetMessage());
        Assert.Contains(Advice, reported.GetMessage());
    }

    [Fact]
    public void Compound_and_increment_writes_warn()
    {
        Assert.Single(Report("        hero.Hp += 5;"));
        Assert.Single(Report("        hero.Hp++;"));
    }

    /// <summary>The advice is the archetype's, not the mixin's.</summary>
    [Fact]
    public void The_same_mixin_on_an_unadvised_archetype_is_left_alone()
        => Assert.Empty(Report("        npc.Hp = 5;"));

    [Fact]
    public void Another_property_of_the_archetype_is_left_alone()
        => Assert.Empty(Report("        hero.Stamina = 5;"));

    [Fact]
    public void Reading_is_left_alone()
        => Assert.Empty(Report("        var read = hero.Hp;"));

    /// <summary>READYM017 already refuses it.</summary>
    [Fact]
    public void A_client_is_left_to_READYM017()
        => Assert.Empty(Report("        hero.Hp = 5;", runtime: "Client"));

    /// <summary>Authoring, as READYM017 allows. The handler is Hero's own, in Declarations.</summary>
    [Fact]
    public void A_write_in_a_create_handler_is_left_alone()
        => Assert.Empty(Report(""));
}
