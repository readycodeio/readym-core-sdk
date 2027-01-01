using Microsoft.CodeAnalysis;
using Xunit;

namespace ReadyM.Api.Generators.Tests.Archetypes;

/// <summary>
/// A shape a mod includes brings the same whether it is in the mod's own project or in a compiled assembly, which is read back from what was
/// generated for it there.
/// </summary>
public sealed class ShapeFromAnotherAssemblyTests(ITestOutputHelper output)
{
    private const string Library = """
        using Friflo.Engine.ECS;
        using ReadyM.Native.Container;
        using ReadyM.SDK.Attributes;

        namespace Library;

        [ArchetypeMixin(Replication.Anyone)]
        public readonly partial struct Mood
        {
            /// <summary>How good it is.</summary>
            public partial int Level { get; set; }
            [Predictable] public partial int Guess { get; set; }
            public partial int Fixed { get; }
            public partial string? Name { get; set; }
            private partial int Kept { get; set; }
            public int Doubled => Level * 2;
            public int Halved { get => Level / 2; set { } }
        }

        [ArchetypeMixin(Replication.Anyone)]
        public readonly partial struct Pack { private partial NativeList<int> Items { get; set; } }

        public struct LooksComponent : IComponent
        {
            public int FaceMorphsSourcePath;
            public int FaceMorphSource;
            public int Sex;
            public int FaceMorphCount => 0;
            public int GetFaceMorph(int index) => 0;
            public void SetFaceMorph(int index, int value) { }
        }

        [ArchetypeMixin(Replication.None)]
        [ExplicitComponent(typeof(LooksComponent))]
        [ExplicitCollection("FaceMorph")]
        public readonly partial struct Look
        {
            public partial int FaceMorphsSourcePath { get; set; }
            public partial int FaceMorphSource { get; set; }
            public partial int Sex { get; set; }
        }

        [Archetype(Replication = Replication.ServerAuthoritative)]
        public readonly partial struct Being { public partial int Age { get; set; } }

        """;

    private const string Mod = """
        [Archetype]
        [Include(typeof(Library.Mood))]
        [Include(typeof(Library.Look), "Outer")]
        [Include(typeof(Library.Pack))]
        [IncludeArchetype(typeof(Library.Being))]
        public readonly partial struct Hero;
        """;

    [Theory]
    [InlineData(ModSide.Common)]
    [InlineData(ModSide.Server)]
    [InlineData(ModSide.Client)]
    public void What_it_brings_is_the_same(ModSide side)
    {
        var inOneProject = GeneratedMod.Build(output, [("Library.cs", Library), ("Mod.cs", "using ReadyM.SDK.Attributes; namespace Mod; " + Mod)], side, GeneratedMod.SdkInternals).AssertBuilds();
        var fromAnother = GeneratedMod.Build(output, "using ReadyM.SDK.Attributes; namespace Mod; " + Mod, side,
            references: GeneratedMod.Build(output, Library, name: GeneratedMod.SdkInternals)).AssertBuilds();

        Assert.Equal(MembersOf(inOneProject), MembersOf(fromAnother));
        Assert.Contains("int OuterFaceMorphsSourcePath { get; set; }", MembersOf(fromAnother));
        Assert.Contains("int OuterFaceMorphSource { get; set; }", MembersOf(fromAnother));

        // A client writes what is replicated through its token
        Assert.Contains(side == ModSide.Client ? "int Level { get; }" : "int Level { get; set; }", MembersOf(fromAnother));

        // A compiled assembly lists its members in another order, so each line is looked for and not its place
        Assert.Equal(LinesOf(inOneProject), LinesOf(fromAnother));
    }

    private static IEnumerable<string> LinesOf(GeneratedMod mod)
        => mod.FileOf("Mod.Hero.Archetype.g.cs").Split('\n').Select(line => line.Trim()).Order(StringComparer.Ordinal);

    /// <summary>The compiler refuses the type as well, without saying what would help.</summary>
    [Fact]
    public void A_component_another_assembly_keeps_to_itself_is_an_error()
    {
        var library = GeneratedMod.Build(output, "namespace Library; internal struct HiddenComponent : Friflo.Engine.ECS.IComponent { public int Level; }", name: "Library");

        Assert.Equal(["CS0122", "READYM007"], GeneratedMod.Build(output, """
            using ReadyM.SDK.Attributes;
            namespace Mod;
            [ArchetypeMixin(Replication.None)] [ExplicitComponent(typeof(Library.HiddenComponent))] public readonly partial struct Hidden;
            """, name: GeneratedMod.SdkInternals, references: library).ErrorIds);
    }

    private static IReadOnlyList<string> MembersOf(GeneratedMod mod)
        => [.. mod.Compilation.GetTypeByMetadataName("Mod.Hero")!.GetMembers()
            .Where(member => member.DeclaredAccessibility == Accessibility.Public)
            .Select(member => member is IPropertySymbol property
                ? $"{property.Type} {property.Name} {{{(property.GetMethod is null ? "" : " get;")}{(property.SetMethod is null ? "" : " set;")} }}"
                : member.ToDisplayString())
            .Where(member => !member.EndsWith(".get") && !member.EndsWith(".set"))
            .Order(StringComparer.Ordinal)];
}
