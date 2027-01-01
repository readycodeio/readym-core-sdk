using Microsoft.CodeAnalysis;
using Xunit;

namespace ReadyM.Api.Generators.Tests;

/// <summary>What the generators say about themselves: that one failed on a type, and where C++ goes.</summary>
public sealed class GeneratorReportTests(ITestOutputHelper output)
{
    /// <summary>A mask that is a method is nothing a generator can work with, and it stops at it.</summary>
    [Theory]
    [InlineData("[DeriveINetworkedComponent]", "DNC001")]
    [InlineData("[DeriveSavableComponent]", "DSC001")]
    public void A_type_a_generator_fails_on_is_an_error(string attribute, string id)
        => GeneratedMod.Build(output, $$"""
            using Friflo.Engine.ECS;
            using ReadyM.Api.Generators;
            using ReadyM.Api.Multiplayer.Generators;
            namespace Mod;
            {{attribute}} public partial struct Held : IComponent { private int _a; private void _dirtyMask() { } }
            """, name: GeneratedMod.SdkInternals).AssertOnlyError(id, "Unsupported symbol type for dirty mask");

    [Fact]
    public void Cpp_without_a_folder_is_an_error()
        => Assert.Equal("CPP002", Assert.Single(RunCpp(new() { ["build_property.GeneratedCppEnabled"] = "true" })).Id);

    [Fact]
    public void Cpp_is_written_to_its_folder_and_the_build_says_where()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, nameof(Cpp_is_written_to_its_folder_and_the_build_says_where));
        var said = Assert.Single(RunCpp(new() { ["build_property.GeneratedCppEnabled"] = "true", ["build_property.GeneratedCppPath"] = folder }));
        var header = Path.Combine(folder, "HeldGeneratedBase.g.h");

        Assert.Equal(("CPP001", DiagnosticSeverity.Info), (said.Id, said.Severity));
        Assert.Contains(header, said.GetMessage());
        Assert.Contains("int32_t _a = 0;", File.ReadAllText(header));
    }

    private IEnumerable<Diagnostic> RunCpp(Dictionary<string, string> buildProperties)
        => SourceGeneratorTestHelper.RunGenerators([("Mod.cs", """
            using Friflo.Engine.ECS;
            using ReadyM.Api.Attributes;
            namespace Mod;
            [NativeComponent] public struct Held : IComponent { private int _a; }
            """)], [new DeriveCppNativeComponentGenerator()], output, buildProperties: buildProperties).CompilationDiagnostics;
}
