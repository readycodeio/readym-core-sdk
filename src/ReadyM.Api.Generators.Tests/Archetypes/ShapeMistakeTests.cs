using Xunit;

namespace ReadyM.Api.Generators.Tests.Archetypes;

/// <summary>A mistake in a shape, which nothing would be generated for or which would mean nothing, is the one error the build gives.</summary>
public sealed class ShapeMistakeTests(ITestOutputHelper output)
{
    private const string Usings = """
        using ReadyM.SDK.Archetypes.Core;
        using ReadyM.SDK.Attributes;
        using ReadyM.SDK.Events;

        namespace Mod;

        """;

    [Theory]
    [InlineData("public static class Box { [Archetype] public readonly partial struct Crate; }", "'Crate' is declared inside 'Box'")]
    [InlineData("public static class Box { [ArchetypeMixin(Replication.None)] public readonly partial struct Crate; }", "'Crate' is declared inside 'Box'")]
    [InlineData("[Archetype] public readonly partial record struct Crate;", "'Crate' is a record")]
    [InlineData("[ArchetypeMixin(Replication.None)] public readonly partial record struct Crate;", "'Crate' is a record")]
    public void A_shape_nothing_is_generated_for(string declaration, string error)
        => Build(declaration).AssertOnlyError("READYM066", error);

    [Theory]
    [InlineData("Predictable", "Predictable")]
    [InlineData("Index", "Index")]
    [InlineData("ExplicitMember(\"B\")", "ExplicitMember")]
    [InlineData("ReadyM.Api.Multiplayer.Generators.Interned", "Interned")]
    [InlineData("ReadyM.Api.Multiplayer.Generators.HalfPrecision", "HalfPrecision")]
    public void A_mark_on_a_computed_property_of_a_shape(string attribute, string mark)
        => Build($$"""
            [Archetype(Replication = Replication.Anyone)]
            public readonly partial struct Crate
            {
                public partial float A { get; set; }
                [{{attribute}}] public float B => A;
            }
            """, name: GeneratedMod.SdkInternals).AssertOnlyError("READYM067", $"'Crate.B' is not one of the shape's values, so [{mark}] on it says nothing");

    private GeneratedMod Build(string source, ModSide side = ModSide.Common, string name = "Mod") => GeneratedMod.Build(output, Usings + source, side, name);
}
