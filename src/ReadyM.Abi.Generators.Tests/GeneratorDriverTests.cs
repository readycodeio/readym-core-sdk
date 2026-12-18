using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using ReadyM.Abi;

namespace ReadyM.Abi.Generators.Tests;

// The generator over source of each test's own: what it refuses, with which id and message, and how names project to Lua.
public sealed class GeneratorDriverTests
{
    private sealed class LuaFile(string path, string text) : AdditionalText
    {
        public override string Path => path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
    }

    private static (ImmutableArray<Diagnostic> Diagnostics, ImmutableArray<GeneratedSourceResult> Sources, ImmutableArray<Diagnostic> CompileErrors) Run(string source, params LuaFile[] lua)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path))
            .Append(MetadataReference.CreateFromFile(typeof(SdkExportAttribute).Assembly.Location));
        var compilation = CSharpCompilation.Create(
            "Driver.Contracts",
            [CSharpSyntaxTree.ParseText(source)],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));

        var driver = CSharpGeneratorDriver.Create([new SdkExportGenerator().AsSourceGenerator()], additionalTexts: lua)
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
        var result = driver.GetRunResult().Results.Single();
        var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToImmutableArray();
        return (result.Diagnostics, result.GeneratedSources, errors);
    }

    [Fact]
    public void Unsupported_parameter_and_return_types_are_RMABI001_and_nothing_is_generated()
    {
        var (diagnostics, sources, _) = Run("""
            using ReadyM.Abi;
            namespace Mods;
            [SdkExport] public interface IBad
            {
                void TakesGuid(System.Guid id);
                System.Guid ReturnsGuid();
                void TakesRef(ref int value);
                void TakesFunc(System.Func<int> f);
                void TakesStringCallback(System.Action<string> f);
            }
            """);

        Assert.Equal(
            [
                "RMABI001: 'Mods.IBad.TakesGuid' uses System.Guid, which the host ABI cannot carry yet: use bool, int, uint, long, double or string",
                "RMABI001: 'Mods.IBad.ReturnsGuid' uses System.Guid as a return type, which the host ABI cannot carry yet: use bool, int, uint, long, double or string",
                "RMABI001: 'Mods.IBad.TakesRef' uses a ref parameter, which the host ABI cannot carry yet: use bool, int, uint, long, double or string",
                "RMABI001: 'Mods.IBad.TakesFunc' uses System.Func<int>, which the host ABI cannot carry yet: use bool, int, uint, long, double or string",
                "RMABI001: 'Mods.IBad.TakesStringCallback' uses System.Action<string>, which the host ABI cannot carry yet: use bool, int, uint, long, double or string",
            ],
            diagnostics.Select(d => $"{d.Id}: {d.GetMessage()}"));
        Assert.Empty(sources);
    }

    [Fact]
    public void An_overload_is_RMABI002_and_a_property_or_event_is_RMABI003()
    {
        var (diagnostics, _, _) = Run("""
            using ReadyM.Abi;
            namespace Mods;
            [SdkExport] public interface IBad
            {
                void Send(int value);
                void Send(long value);
                int Count { get; }
                event System.Action Changed;
            }
            """);

        Assert.Equal(
            [
                "RMABI002: 'Mods.IBad.Send' is overloaded: Lua cannot tell overloads apart, so give each a distinct name",
                "RMABI003: 'Mods.IBad.Count' is a property: an exported interface holds methods only in this version",
                "RMABI003: 'Mods.IBad.Changed' is a event: an exported interface holds methods only in this version",
            ],
            diagnostics.Select(d => $"{d.Id}: {d.GetMessage()}"));
    }

    [Fact]
    public void A_valid_interface_beside_an_invalid_one_is_still_generated_and_compiles()
    {
        var (diagnostics, sources, errors) = Run("""
            using ReadyM.Abi;
            namespace Mods;
            [SdkExport] public interface IGood { int Count(); }
            [SdkExport] public interface IBad { void Take(System.Guid id); }
            """);

        Assert.Equal("RMABI001", Assert.Single(diagnostics).Id);
        Assert.Equal(["SdkExports.g.cs", "SdkFn.g.cs", "SdkProxies.g.cs", "SdkSchema.g.cs"], sources.Select(s => s.HintName).Order());
        Assert.DoesNotContain("IBad", string.Concat(sources.Select(s => s.SourceText.ToString())));
        Assert.Empty(errors.Where(e => e.Location.SourceTree?.FilePath.EndsWith(".g.cs") == true));
    }

    [Fact]
    public void Names_project_to_snake_case_with_acronyms_split_and_lua_keywords_escaped()
    {
        var (_, sources, errors) = Run("""
            using ReadyM.Abi;
            namespace Mods;
            [SdkExport] public interface IHTTPServerStats
            {
                int GetHTTPCount();
                bool And(bool value);
                long Value2Max();
            }
            [SdkExport] public interface IEnd { void Ping(); }
            """);

        var schema = sources.Single(s => s.HintName == "SdkSchema.g.cs").SourceText.ToString();
        Assert.Contains("  end_ = {", schema);
        Assert.Contains("  http_server_stats = {", schema);
        Assert.Contains("    get_http_count = { fn = 0x", schema);
        Assert.Contains("    and_ = { fn = 0x", schema);
        Assert.Contains("    value2_max = { fn = 0x", schema);
        Assert.Empty(errors);
    }

    [Fact]
    public void A_lua_file_s_export_becomes_an_interface_with_its_docs_and_a_proxy_that_compiles_and_no_dispatch_or_schema()
    {
        var (diagnostics, sources, errors) = Run(
            "namespace Mods; public sealed class Uses(TestMod2.ICounter counter) { public int Twice(int n) => counter.Add(n) * 2; }",
            new LuaFile("/mods/TestMod2/server/main.lua", """
                ---@export
                ---@class TestMod2.Counter
                local counter = {}

                ---Adds to the count & returns <the> total.
                ---@param amount i32
                ---@return i32
                function counter.add(amount) return amount end

                ---@param who string
                ---@return string
                function counter.greeted_by(who) return who end

                return {}
                """),
            new LuaFile("/mods/TestMod2/notes.txt", "---@export not Lua"));

        Assert.Empty(diagnostics);
        Assert.Empty(errors);
        Assert.Equal(["SdkFn.g.cs", "SdkLuaContracts.g.cs", "SdkProxies.g.cs"], sources.Select(s => s.HintName).Order());

        var contracts = sources.Single(s => s.HintName == "SdkLuaContracts.g.cs").SourceText.ToString();
        Assert.Contains("namespace TestMod2", contracts);
        Assert.Contains("    /// <summary>TestMod2.Counter in main.lua, declared in Lua; calls reach the Lua mod that provides it.</summary>\n    public interface ICounter", contracts.ReplaceLineEndings("\n"));
        Assert.Contains("        /// Adds to the count &amp; returns &lt;the&gt; total.", contracts);
        Assert.Contains("        int Add(int @amount);", contracts);
        Assert.Contains("        string GreetedBy(string @who);", contracts);
        Assert.Contains("public sealed unsafe class ICounterProxy : global::TestMod2.ICounter", sources.Single(s => s.HintName == "SdkProxies.g.cs").SourceText.ToString());
    }

    [Fact]
    public void A_lua_declaration_that_cannot_be_a_contract_is_RMABI004_at_its_file_and_line()
    {
        var (diagnostics, sources, _) = Run("namespace Mods;", new LuaFile("/mods/Bad/server/main.lua", """
            ---@export
            ---@class Bad.Thing
            local thing = {}

            ---@param x table
            function thing.take(x) end
            """));

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("RMABI004: main.lua:5: Bad.Thing.take: parameter x is table, which the host ABI cannot carry: use boolean, integer, number or string, or i32, u32, i64 or f64", $"{diagnostic.Id}: {diagnostic.GetMessage()}");
        Assert.Equal(("/mods/Bad/server/main.lua", 4), (diagnostic.Location.GetLineSpan().Path, diagnostic.Location.GetLineSpan().StartLinePosition.Line));
        Assert.Empty(sources);
    }
}
