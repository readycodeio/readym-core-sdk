using System.Reflection;
using Microsoft.CodeAnalysis;
using ReadyM.Api.Generators.Archetypes;
using Xunit;

namespace ReadyM.Api.Generators.Tests.Archetypes;

/// <summary>
/// What the generated code registers for a shape's archetype: one declaration per archetype, with its tags, and one
/// line per target of an [Extends], each into the container a loader passes, listed by the assembly's archetype helper.
/// </summary>
public class ArchetypeRegistrationEmitterTests(ITestOutputHelper output)
{
    private static readonly Assembly[] Sdk =
    [
        typeof(SDK.Attributes.ArchetypeAttribute).Assembly,
        typeof(SDK.Chunks.ChunkSlot).Assembly,
        typeof(SDK.Server.Entities.IEntities).Assembly,
        typeof(SDK.Client.Entities.IEntities).Assembly,
        typeof(Api.Multiplayer.ECS.Components.INetworkedComponent).Assembly
    ];

    private const string Shapes =
        """
        using ReadyM.SDK.Attributes;

        namespace Mod;

        public struct Watched : Friflo.Engine.ECS.ITag;

        public struct Second : Friflo.Engine.ECS.ITag;

        [Archetype(Networked = false)]
        [Tag(typeof(Watched))]
        [Tag(typeof(Second))]
        public readonly partial struct Crate;

        [Archetype(Networked = false)]
        public readonly partial struct Barrel;

        [ArchetypeMixin(Replication.None)]
        [Extends(typeof(Crate))]
        [Extends(typeof(Barrel))]
        public readonly partial struct Label
        {
            public partial int Text { get; set; }
        }
        """;

    [Fact]
    public void An_archetype_declares_itself_with_its_tags_and_no_module_initializer()
    {
        var generated = Generated();

        Assert.Contains(
            "=> global::ReadyM.SDK.Archetypes.ArchetypeRegistrationHelper.Declare<global::Mod.Crate>(services, "
            + "typeof(global::Mod.Watched), typeof(global::Mod.Second));", generated);
        Assert.Contains("=> global::ReadyM.SDK.Archetypes.ArchetypeRegistrationHelper.Declare<global::Mod.Barrel>(services);", generated);
        Assert.DoesNotContain("ArchetypeRegistry.", generated);
        Assert.DoesNotContain("class CrateTags", generated);
        Assert.DoesNotContain("ModuleInitializer", ClassIn(generated, "CrateDeclared"));
    }

    [Fact]
    public void An_extension_registers_one_line_per_target()
    {
        var generated = Generated();

        Assert.Contains("global::ReadyM.SDK.Archetypes.ArchetypeRegistrationHelper.Extend<global::Mod.Crate, global::Mod.Label>(services);", generated);
        Assert.Contains("global::ReadyM.SDK.Archetypes.ArchetypeRegistrationHelper.Extend<global::Mod.Barrel, global::Mod.Label>(services);", generated);
        Assert.DoesNotContain("ModuleInitializer", ClassIn(generated, "LabelExtends"));
    }

    [Fact]
    public void The_archetype_helper_lists_every_declaration_and_extension_in_ordinal_order_and_RegisterAll_lists_none()
    {
        var generated = Generated();
        var helper = ClassIn(generated, "GeneratedArchetypeRegistrationHelper");

        Assert.True(helper.IndexOf("global::Mod.BarrelDeclared.Register(services);", StringComparison.Ordinal)
                    < helper.IndexOf("global::Mod.CrateDeclared.Register(services);", StringComparison.Ordinal));
        Assert.True(helper.IndexOf("global::Mod.CrateDeclared.Register(services);", StringComparison.Ordinal)
                    < helper.IndexOf("global::Mod.LabelExtends.Register(services);", StringComparison.Ordinal));
        Assert.Contains("global::Mod.BarrelDeclared.Register(services);", helper);
        Assert.DoesNotContain("Declared.Register();", generated);
        Assert.DoesNotContain("Extends.Register();", generated);
    }

    [Fact]
    public void The_generated_code_compiles()
    {
        var run = Run();
        var generated = run.GeneratedSyntaxTrees.ToHashSet();

        Assert.Empty(run.OutputDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Error
                                                      && d.Location.SourceTree is { } tree
                                                      && generated.Contains(tree)));
    }

    /// <summary>The text of one generated class, from its declaration to the next class.</summary>
    private static string ClassIn(string generated, string name)
    {
        var start = generated.IndexOf($"class {name}", StringComparison.Ordinal);
        Assert.True(start >= 0, $"No class {name} was generated");

        var next = generated.IndexOf("class ", start + 6, StringComparison.Ordinal);
        return next < 0 ? generated[start..] : generated[start..next];
    }

    private string Generated() => string.Concat(Run().GeneratedSyntaxTrees.Select(tree => tree.ToString()));

    private SourceGeneratorTestHelper.GeneratorRunResult Run()
        => SourceGeneratorTestHelper.RunGenerators(
            [("Shapes.cs", Shapes)],
            [new ArchetypeGenerator(), new ArchetypeMixinGenerator(), new RegistrationAggregatorGenerator()],
            output,
            Sdk,
            SourceGeneratorTestHelper.SdkInternalsAssembly);
}
