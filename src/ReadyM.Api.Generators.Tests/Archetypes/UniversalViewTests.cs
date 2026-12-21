using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ReadyM.Api.Generators.Archetypes;
using Xunit;

namespace ReadyM.Api.Generators.Tests.Archetypes;

/// <summary>
/// A view is generated for every shape, whichever side the project is for. What follows the side is only the walk by
/// view (a side member, generated in the project for the side), and a target whose runtime cannot carry a view gets none.
/// </summary>
public class UniversalViewTests(ITestOutputHelper output)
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
    private const string ClientQuery = "global::ReadyM.SDK.Client.Entities.EntityQuery";
    private const string ServerQuery = "global::ReadyM.SDK.Server.Entities.EntityQuery";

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

    /// <summary>A project referencing the SDK and the halves named, stating the side if it says one.</summary>
    private SourceGeneratorTestHelper.GeneratorRunResult Run(string? runtime = null, bool client = false, bool server = false)
        => SourceGeneratorTestHelper.RunGenerators(
            [("Declarations.cs", Declarations)],
            [new ArchetypeGenerator(), new ArchetypeMixinGenerator(), new SideMembersGenerator(), new ChunkCombinationGenerator()],
            output,
            Sdk,
            buildProperties: runtime is null ? null : new Dictionary<string, string> { ["build_property.SdkRuntime"] = runtime },
            withoutReferences: [.. new[] { client ? null : ClientHalf, server ? null : ServerHalf }.OfType<string>()]);

    private static string Generated(SourceGeneratorTestHelper.GeneratorRunResult result)
        => string.Join("\n", result.GeneratedSyntaxTrees.Select(tree => tree.GetText().ToString()));

    private static string FileOf(SourceGeneratorTestHelper.GeneratorRunResult result, string name)
        => result.GeneratedSyntaxTrees.Select(tree => tree.GetText().ToString()).Single(text => text.Contains($"struct {name} :"));

    private static Diagnostic[] Errors(Compilation compilation)
        => [.. compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error)];

    // -- a project that references the SDK and neither half ---------------------------------------------

    [Fact]
    public void A_shared_project_gets_chunk_accessors()
    {
        var text = Generated(Run());

        Assert.Contains("GetHp(in global::ReadyM.SDK.Chunks.ComponentChunk chunk, int index)", text);
        Assert.Contains("SetHp(in global::ReadyM.SDK.Chunks.ComponentChunk chunk, int index", text);
    }

    [Fact]
    public void A_shared_project_gets_the_view_of_each_shape()
    {
        var text = Generated(Run());

        Assert.Contains("readonly ref struct VitalsView : global::ReadyM.SDK.Chunks.IArchetypeChunkView<global::Mod.VitalsView>", text);
        Assert.Contains("readonly ref struct NpcView : global::ReadyM.SDK.Chunks.IArchetypeChunkView<global::Mod.NpcView>", text);
    }

    /// <summary>
    /// Of and the extension convert from the internal component API, which only the game integration does: a project
    /// that is for a mod, or for nothing in particular, gets neither.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("Common")]
    [InlineData("Client")]
    [InlineData("Server")]
    public void A_project_that_is_not_a_host_gets_no_Of_and_no_ViewOf_class(string? runtime)
    {
        var text = Generated(Run(runtime));

        Assert.Contains("readonly ref struct VitalsView", text);
        Assert.Contains("readonly ref struct NpcView", text);
        Assert.DoesNotContain(" Of(", text);
        Assert.DoesNotContain("ViewOf", text);
        Assert.DoesNotContain("AsView", text);
    }

    [Theory]
    [InlineData("CommonHost")]
    [InlineData("ClientHost")]
    [InlineData("ServerHost")]
    [InlineData("Both")]
    public void A_host_project_gets_Of_and_AsView_and_both_are_internal(string runtime)
    {
        var text = Generated(Run(runtime));

        Assert.Contains("internal static global::Mod.VitalsView Of(ref global::Mod.VitalsComponent component, in global::Friflo.Engine.ECS.RawEntity entity", text);
        Assert.Contains("internal static class VitalsViewOf", text);
        Assert.Contains("public static global::Mod.VitalsView AsView(this ref global::Mod.VitalsComponent component", text);
        Assert.DoesNotContain("public static global::Mod.VitalsView Of(", text);
        Assert.DoesNotContain("public static class VitalsViewOf", text);
    }

    [Theory]
    [InlineData("CommonHost")]
    [InlineData("ClientHost")]
    [InlineData("ServerHost")]
    [InlineData("Both")]
    public void A_host_project_gets_no_Of_over_several_components_and_no_extension(string runtime)
    {
        var text = Generated(Run(runtime));

        Assert.Contains("readonly ref struct NpcView", text);
        Assert.DoesNotContain("NpcView Of(", text);
        Assert.DoesNotContain("NpcViewOf", text);
    }

    [Fact]
    public void A_host_projects_generated_code_compiles()
    {
        var errors = Errors(Run("CommonHost").OutputCompilation);

        Assert.True(errors.Length == 0, string.Join(Environment.NewLine, errors.Select(e => e.ToString())));
    }

    [Fact]
    public void A_shared_project_gets_no_walk_by_view()
    {
        var text = Generated(Run());

        Assert.DoesNotContain("ClientMembers", text);
        Assert.DoesNotContain("ServerMembers", text);
        Assert.DoesNotContain("GetEnumerator", text);
    }

    [Fact]
    public void A_shared_projects_generated_code_compiles()
    {
        var errors = Errors(Run().OutputCompilation);

        Assert.True(errors.Length == 0, string.Join("\n", errors.Select(e => e.ToString())));
    }

    [Fact]
    public void A_shape_including_a_mixin_of_a_shared_project_gets_a_view_over_both()
    {
        var npc = FileOf(Run(), "NpcView");

        Assert.Contains("private readonly global::ReadyM.SDK.Chunks.ComponentChunk _own;", npc);
        Assert.Contains("private readonly global::ReadyM.SDK.Chunks.ComponentChunk _slot2;", npc);
        Assert.Contains("private readonly global::ReadyM.SDK.Chunks.ComponentChunk _slot3;", npc);
        Assert.Contains("public float X", npc);
        Assert.Contains("public int Hp", npc);
        Assert.Contains("public int Faction", npc);
    }

    // -- the walk by view follows the stated side, whatever is referenced --------------------------------

    [Theory]
    [InlineData("Client", ClientQuery, ServerQuery)]
    [InlineData("ClientHost", ClientQuery, ServerQuery)]
    [InlineData("Server", ServerQuery, ClientQuery)]
    [InlineData("ServerHost", ServerQuery, ClientQuery)]
    public void A_stated_side_gets_its_own_binding_with_nothing_referenced(string runtime, string present, string absent)
    {
        var text = Generated(Run(runtime));

        Assert.Contains($"{present}<global::Mod.Npc>", text);
        Assert.DoesNotContain($"{absent}<", text);
    }

    [Fact]
    public void Both_gets_both_bindings()
    {
        var text = Generated(Run("Both"));

        Assert.Contains($"{ClientQuery}<global::Mod.Npc>", text);
        Assert.Contains($"{ServerQuery}<global::Mod.Npc>", text);
    }

    [Fact]
    public void Common_gets_no_walk_even_with_both_halves_referenced()
    {
        var text = Generated(Run("Common", client: true, server: true));

        Assert.Contains("readonly ref struct NpcView", text);
        Assert.DoesNotContain("GetEnumerator", text);
    }

    /// <summary>A walk for a half the project does not reference does not compile, which is the message.</summary>
    [Fact]
    public void A_stated_host_without_its_half_gets_the_binding_and_it_does_not_compile()
    {
        var result = Run("ClientHost");

        Assert.Contains($"{ClientQuery}<global::Mod.Npc>", Generated(result));

        var errors = Errors(result.OutputCompilation);

        Assert.NotEmpty(errors);
        Assert.Contains(errors, e => e.Id == "CS0234" && e.GetMessage().Contains("Client"));
    }

    [Fact]
    public void The_binding_of_a_referenced_half_compiles()
    {
        var errors = Errors(Run("Server", server: true).OutputCompilation);

        Assert.True(errors.Length == 0, string.Join("\n", errors.Select(e => e.ToString())));
    }

    // -- the queries each side binds ----------------------------------------------------------------------

    [Theory]
    [InlineData("Common", 0, 0)]
    [InlineData("CommonHost", 0, 0)]
    [InlineData("Client", 1, 0)]
    [InlineData("ClientHost", 1, 0)]
    [InlineData("Server", 0, 1)]
    [InlineData("ServerHost", 0, 1)]
    [InlineData("Both", 1, 1)]
    public void Each_side_binds_the_queries_of_its_half(string kind, int clients, int servers)
    {
        var queries = SdkRuntime.Queries(Enum.Parse<SdkSupportKind>(kind));

        Assert.Equal(clients, queries.Count(q => q.Qualified == ClientQuery));
        Assert.Equal(servers, queries.Count(q => q.Qualified == ServerQuery));
        Assert.Equal(clients + servers, queries.Length);
    }

    [Fact]
    public void A_half_binds_one_to_six_shapes()
    {
        foreach (var query in SdkRuntime.Queries(SdkSupportKind.Both))
        {
            Assert.All(Enumerable.Range(1, 6), arity => Assert.True(query.Supports(arity)));
            Assert.False(query.Supports(0));
            Assert.False(query.Supports(7));
        }
    }

    // -- a target that cannot carry a view -----------------------------------------------------------------

    /// <summary>
    /// A corlib the way netstandard2.0 has it: no RuntimeFeature, so no reference fields. Built from source because the
    /// test host's own runtime has them.
    /// </summary>
    private const string OldCorlib =
        """
        namespace System
        {
            public class Object { }
            public class Void { }
            public abstract class ValueType { }
            public abstract class Enum { }
            public struct Int32 { }
            public struct Boolean { }
            public class String { }
            public class Type { }
            public enum AttributeTargets { All = 32767 }
            public class Attribute { }
            public sealed class AttributeUsageAttribute : Attribute { public AttributeUsageAttribute(AttributeTargets t) { } }
        }
        """;

    private static CSharpCompilation OldTarget(string source)
    {
        var corlib = CSharpCompilation.Create(
            "OldCorlib",
            [CSharpSyntaxTree.ParseText(OldCorlib)],
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        return CSharpCompilation.Create(
            "OldTarget",
            [CSharpSyntaxTree.ParseText(source)],
            [corlib.ToMetadataReference()],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    [Fact]
    public void A_target_without_reference_fields_carries_no_views()
        => Assert.False(ChunkNames.TargetCarriesViews(OldTarget("class C { }")));

    [Fact]
    public void A_target_with_reference_fields_carries_views()
        => Assert.True(ChunkNames.TargetCarriesViews(
            SourceGeneratorTestHelper.CreateCompilation("class C { }", output)));

    /// <summary>The one thing a generator does not emit: no view, no accessors on the chunk, and no error.</summary>
    [Fact]
    public void A_target_without_reference_fields_gets_no_view_and_no_error()
    {
        const string source =
            """
            namespace ReadyM.SDK.Attributes
            {
                public sealed class ArchetypeMixinAttribute : System.Attribute { public ArchetypeMixinAttribute(int replication) { } }
            }

            namespace Mod
            {
                [ReadyM.SDK.Attributes.ArchetypeMixin(0)]
                public partial struct Vitals { }
            }
            """;

        GeneratorDriver driver = CSharpGeneratorDriver.Create(new ArchetypeMixinGenerator().AsSourceGenerator());
        driver = driver.RunGeneratorsAndUpdateCompilation(OldTarget(source), out _, out _);

        var result = driver.GetRunResult();

        Assert.Null(result.Results.Single().Exception);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);

        var generated = string.Join("\n", result.GeneratedTrees.Select(tree => tree.GetText().ToString()));

        Assert.DoesNotContain("ComponentChunk", generated);
        Assert.DoesNotContain("VitalsView", generated);
    }
}
