using System.Reflection;
using Microsoft.CodeAnalysis;
using ReadyM.Api.Generators.Mods;
using Xunit;

namespace ReadyM.Api.Generators.Tests.Mods;

/// <summary>
/// What [ModEntry] makes of a class, and what it refuses. A mod is entered through exactly one of
/// them, and its Register and Init are found by name rather than by an attribute, so both are worth pinning from
/// either side. The analyzer is what says so, since a generator's diagnostics never reach the editor.
/// </summary>
public class ModEntryGeneratorTests(ITestOutputHelper output)
{
    private static readonly Assembly[] Sdk = [typeof(SDK.Attributes.ModEntryAttribute).Assembly];

    private static string Source(string entry) =>
        $$"""
          using ReadyM.Api.DI;
          using ReadyM.SDK.Attributes;

          namespace Mod;

          {{entry}}
          """;

    private string Generated(string entry)
    {
        var result = SourceGeneratorTestHelper.RunGenerators(
            [("Entry.cs", Source(entry))], [new ModEntryGenerator()], output, Sdk);

        return string.Concat(result.GeneratedSyntaxTrees.Select(tree => tree.ToString()));
    }

    private Diagnostic[] Reported(string entry)
    {
        var result = SourceGeneratorTestHelper.RunGenerators(
            [("Entry.cs", Source(entry))], [new ModEntryGenerator()], output, Sdk);

        return [.. SourceGeneratorTestHelper.Analyze(result.OutputCompilation, new ModEntryAnalyzer())];
    }

    private void AssertReports(string id, string entry)
    {
        var reported = Reported(entry);

        Assert.Contains(reported, diagnostic => diagnostic.Id == id);
        Assert.All(reported.Where(d => d.Id == id), d => Assert.Equal(DiagnosticSeverity.Error, d.Severity));
    }

    // -- what it writes ----------------------------------------------------------------------------

    /// <summary>Its loader finds the entry by its attribute and creates it, so nothing registers it.</summary>
    [Fact]
    public void No_registration_is_emitted_for_the_entry()
    {
        var generated = Generated("[ModEntry] public sealed partial class Entry;");

        Assert.DoesNotContain("ModEntryRegistry", generated);
        Assert.DoesNotContain("Registration", generated);
    }

    /// <summary>
    /// The folder is written on rather than asked for, so a mod reads it without a constructor
    /// parameter the loader would have to supply.
    /// </summary>
    [Fact]
    public void It_is_given_the_folder_it_was_loaded_from()
        => Assert.Contains(
            "public string ModDirectory { get; private set; }",
            Generated("[ModEntry] public sealed partial class Entry;"));

    [Fact]
    public void Register_and_Init_are_forwarded_with_their_parameter_types()
    {
        var generated = Generated("""
            [ModEntry]
            public sealed partial class Entry
            {
                private void Register(IDependencyRegistrar services) { }

                private void Init(IDependencyResolver services) { }
            }
            """);

        Assert.Contains("IModEntry.Register(global::ReadyM.Api.DI.IDependencyRegistrar services)", generated);
        Assert.Contains("=> Register(services);", generated);
        Assert.Contains("IModEntry.Init(global::ReadyM.Api.DI.IDependencyResolver services)", generated);
        Assert.Contains("=> Init(services);", generated);
    }

    /// <summary>A mod that adds nothing or starts nothing leaves the matching method out.</summary>
    [Fact]
    public void Register_and_Init_are_optional()
    {
        var generated = Generated("[ModEntry] public sealed partial class Entry;");

        Assert.Contains("IModEntry.Register(", generated);
        Assert.Contains("IModEntry.Init(", generated);
        Assert.DoesNotContain("=> Register(services);", generated);
        Assert.DoesNotContain("=> Init(services);", generated);
    }

    // -- what it refuses ---------------------------------------------------------------------------

    [Fact]
    public void An_entry_point_that_is_not_partial_is_refused()
        => AssertReports("READYM027", "[ModEntry] public sealed class Entry { }");

    [Fact]
    public void An_entry_point_that_is_not_sealed_is_refused()
        => AssertReports("READYM044", "[ModEntry] public partial class Entry { }");

    /// <summary>A public init would be callable by anything, and the loader calls it exactly once.</summary>
    [Theory]
    [InlineData("public void Init(IDependencyResolver services) { }")]
    [InlineData("private static void Init(IDependencyResolver services) { }")]
    [InlineData("private int Init(IDependencyResolver services) => 0;")]
    [InlineData("private void Init(int unused) { }")]
    [InlineData("private void Init() { }")]
    public void An_init_the_loader_cannot_call_is_refused(string init)
        => AssertReports("READYM045", $"[ModEntry] public sealed partial class Entry {{ {init} }}");

    [Theory]
    [InlineData("private static void Register(IDependencyRegistrar services) { }")]
    [InlineData("public void Register(IDependencyRegistrar services) { }")]
    [InlineData("private void Register(IDependencyContainer services) { }")]
    public void A_register_the_scan_cannot_call_is_refused(string register)
        => AssertReports("READYM055", $"[ModEntry] public sealed partial class Entry {{ {register} }}");

    /// <summary>Its loader creates it before the container exists, so there is nothing to fill a parameter from.</summary>
    [Theory]
    [InlineData("[ModEntry] public sealed partial class Entry { public Entry(int value) { } }")]
    [InlineData("[ModEntry] public sealed partial class Entry(Microsoft.Extensions.Logging.ILogger logger);")]
    public void An_entry_whose_constructor_takes_parameters_is_refused(string entry)
        => AssertReports("READYM056", entry);

    [Fact]
    public void An_entry_with_a_private_parameterless_constructor_is_accepted()
    {
        Assert.DoesNotContain(
            Reported("[ModEntry] public sealed partial class Entry { private Entry() { } }"),
            diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        Assert.Contains(
            "IModEntry.Init(",
            Generated("[ModEntry] public sealed partial class Entry { private Entry() { } }"));
    }

    /// <summary>A mod is entered once, so a second one is a question the loader has no answer to.</summary>
    [Fact]
    public void A_second_entry_point_is_refused()
        => AssertReports(
            "READYM030",
            """
            [ModEntry] public sealed partial class Entry;

            [ModEntry] public sealed partial class Other;
            """);
}
