using System.Reflection;
using Microsoft.CodeAnalysis;
using ReadyM.Api.Generators.Archetypes;
using Xunit;

namespace ReadyM.Api.Generators.Tests.Archetypes;

/// <summary>
/// A shape's view can be made over a component a caller already holds: a static Of on the view, and for a view over
/// one component an AsView on the component.
/// </summary>
public class ViewFromComponentTests(ITestOutputHelper output)
{
    private static readonly Assembly[] Sdk =
    [
        typeof(SDK.Attributes.ArchetypeAttribute).Assembly,
        typeof(SDK.Chunks.ChunkSlot).Assembly,
        typeof(SDK.Server.Entities.IEntities).Assembly,
        typeof(SDK.Client.Entities.IEntities).Assembly,
        typeof(Api.Multiplayer.ECS.Components.INetworkedComponent).Assembly
    ];

    private const string Prelude =
        """
        using Friflo.Engine.ECS;
        using ReadyM.SDK.Attributes;
        using ReadyM.SDK.Entities;

        namespace Mod;

        """;

    private const string Flora =
        """
        [ArchetypeMixin(Replication.None)]
        public readonly partial struct FloraState
        {
            public partial bool IsHarvested { get; set; }
        }
        """;

    private const string Hero =
        """
        [ArchetypeMixin(Replication.None)]
        public readonly partial struct Health
        {
            public partial float Value { get; set; }
        }

        [ArchetypeMixin(Replication.None)]
        public readonly partial struct Wallet
        {
            public partial int Balance { get; set; }
        }

        [Archetype(Networked = false)]
        [Include(typeof(Health))]
        [Include(typeof(Wallet))]
        public readonly partial struct Hero;
        """;

    [Fact]
    public void A_view_over_one_component_gets_Of_and_AsView()
    {
        var text = Generated(Flora);

        Assert.Contains(
            "internal static global::Mod.FloraStateView Of(ref global::Mod.FloraStateComponent component, in global::Friflo.Engine.ECS.RawEntity entity, global::ReadyM.SDK.Entities.EntityHandle world)",
            text);
        Assert.Contains("static class FloraStateViewOf", text);
        Assert.Contains(
            "AsView(this ref global::Mod.FloraStateComponent component, in global::Friflo.Engine.ECS.Entity entity, global::ReadyM.SDK.Entities.EntityHandle world)",
            text);
        Assert.Contains("=> global::Mod.FloraStateView.Of(ref component, in entity.RawEntity, world);", text);
    }

    [Fact]
    public void The_extension_has_no_overload_taking_the_raw_entity()
    {
        var text = Generated(Flora);

        Assert.DoesNotContain("AsView(this ref global::Mod.FloraStateComponent component, in global::Friflo.Engine.ECS.RawEntity", text);
        Assert.Equal(1, text.Split("AsView(this ref").Length - 1);
    }

    [Fact]
    public void Generated_code_holds_no_static_field()
    {
        var text = Generated(Flora + Hero);

        Assert.DoesNotContain("static readonly", text);
    }

    [Fact]
    public void The_extension_class_and_each_AsView_are_hidden_from_IntelliSense()
    {
        var lines = Generated(Flora).Split('\n').Select(line => line.Trim()).ToList();
        var hidden = "[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]";

        var declarations = lines
            .Select((line, index) => (line, index))
            .Where(pair => pair.line.Contains("static class FloraStateViewOf") || pair.line.Contains(" AsView(this ref"))
            .ToList();

        Assert.Equal(2, declarations.Count);

        foreach (var (_, index) in declarations)
        {
            Assert.Equal(hidden, lines[index - 1]);
            Assert.Equal("/// <exclude />", lines[index - 2]);
        }
    }

    [Fact]
    public void An_archetype_that_only_includes_a_mixin_gets_Of_and_no_extension_and_leaves_the_mixins_AsView_alone()
    {
        var text = Generated(Flora + """

            [Archetype(Networked = false)]
            [Include(typeof(FloraState))]
            public readonly partial struct Bush;
            """);

        Assert.Contains("internal static global::Mod.BushView Of(ref global::Mod.FloraStateComponent component", text);
        Assert.DoesNotContain("BushViewOf", text);
        Assert.Contains("FloraStateViewOf", text);
        Assert.Contains("global::Mod.FloraStateView AsView(this ref global::Mod.FloraStateComponent component", text);
        Assert.DoesNotContain("AsBushView", text);
        Assert.DoesNotContain("AsFloraStateView", text);
    }

    [Fact]
    public void A_view_over_several_components_gets_Of_with_a_ref_for_each_in_slot_order_and_no_AsView()
    {
        var text = Generated(Hero);

        Assert.Contains(
            "internal static global::Mod.HeroView Of(ref global::Mod.HealthComponent healthComponent, ref global::Mod.WalletComponent walletComponent, in global::Friflo.Engine.ECS.RawEntity entity, global::ReadyM.SDK.Entities.EntityHandle world)",
            text);
        Assert.DoesNotContain("HeroViewOf", text);
    }

    [Fact]
    public void A_shape_that_cannot_be_walked_by_chunk_gets_neither()
    {
        var text = Generated(
            """
            [ArchetypeMixin(Replication.None)]
            public readonly partial struct Nothing;
            """);

        Assert.DoesNotContain("NothingView", text);
        Assert.DoesNotContain("AsView", text);
    }

    [Fact]
    public void Two_shapes_over_one_component_are_told_apart_by_name()
    {
        var text = Generated(Core + Shapes);

        Assert.Contains("AsReadingView(this ref global::Mod.CoreComponent component, in global::Friflo.Engine.ECS.Entity entity, global::ReadyM.SDK.Entities.EntityHandle world)", text);
        Assert.Contains("AsMeterView(this ref global::Mod.CoreComponent component, in global::Friflo.Engine.ECS.Entity entity, global::ReadyM.SDK.Entities.EntityHandle world)", text);
        Assert.DoesNotContain(" AsView(", text);
    }

    [Fact]
    public void A_single_explicit_shape_over_a_component_gets_plain_AsView()
    {
        var text = Generated(Core + """

            [ArchetypeMixin(Replication.None)]
            [ExplicitComponent(typeof(CoreComponent))]
            public readonly partial struct Reading
            {
                public partial int Value { get; }
            }
            """);

        Assert.Contains("ReadingView AsView(this ref global::Mod.CoreComponent component, in global::Friflo.Engine.ECS.Entity entity, global::ReadyM.SDK.Entities.EntityHandle world)", text);
        Assert.DoesNotContain("AsReadingView", text);
    }

    private const string Core =
        """
        public struct CoreComponent : IComponent
        {
            public int Value;
        }

        """;

    private const string Shapes =
        """
        [ArchetypeMixin(Replication.None)]
        [ExplicitComponent(typeof(CoreComponent))]
        public readonly partial struct Reading
        {
            public partial int Value { get; }
        }

        [ArchetypeMixin(Replication.None)]
        [ExplicitComponent(typeof(CoreComponent))]
        public readonly partial struct Meter
        {
            public partial int Value { get; set; }
        }
        """;

    [Fact]
    public void A_public_component_makes_a_public_Of_and_AsView()
    {
        var text = Generated(Core + Shapes);

        Assert.Contains("public static global::Mod.ReadingView Of(ref global::Mod.CoreComponent component", text);
        Assert.Contains("public static class ReadingViewOf", text);
    }

    [Fact]
    public void Everything_generated_compiles_and_a_view_is_made_in_place()
    {
        var run = Run(Flora + Hero + Core + Shapes + """

            public static class Use
            {
                internal static bool Harvested(ref FloraStateComponent flora, in Entity entity, EntityHandle world) => flora.AsView(in entity, world).IsHarvested;

                internal static float Hp(ref HealthComponent health, ref WalletComponent wallet, in RawEntity entity, EntityHandle world)
                    => HeroView.Of(ref health, ref wallet, in entity, world).Value;

                public static int Read(ref CoreComponent core, in Entity entity, EntityHandle world) => core.AsReadingView(in entity, world).Value;
            }
            """);

        Assert.Empty(Errors(run));
    }

    [Fact]
    public void A_view_made_in_place_cannot_outlive_the_component()
    {
        var run = Run(Flora + """

            public static class Use
            {
                internal static FloraStateView Escapes(in Entity entity, EntityHandle world)
                {
                    var component = new FloraStateComponent();
                    return component.AsView(in entity, world);
                }
            }
            """);

        var errors = Errors(run);

        foreach (var error in errors)
            output.WriteLine(error.ToString());

        Assert.Contains(errors, error => error.Id == "CS8347");
    }

    private string Generated(string shapes)
    {
        var run = Run(shapes);

        return string.Join("\n", run.GeneratedSyntaxTrees.Select(tree => tree.ToString()));
    }

    private static List<Diagnostic> Errors(SourceGeneratorTestHelper.GeneratorRunResult run)
        => run.OutputDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToList();

    private SourceGeneratorTestHelper.GeneratorRunResult Run(string shapes)
        => SourceGeneratorTestHelper.RunGenerators(
            [("Shapes.cs", Prelude + shapes)],
            [new ArchetypeGenerator(), new ArchetypeMixinGenerator()],
            output,
            Sdk,
            SourceGeneratorTestHelper.SdkInternalsAssembly);
}
