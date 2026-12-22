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
                void TakesList(System.Collections.Generic.List<int> ids);
                object ReturnsObject();
                void TakesRef(ref int value);
                void TakesFunc(System.Func<int> f);
                void TakesObjectCallback(System.Action<object> f);
            }
            """);

        Assert.Equal(
            [
                "RMABI001: 'Mods.IBad.TakesList' uses System.Collections.Generic.List<int>, which the host ABI cannot carry: use a number, a bool, a string, an enum, an unmanaged struct, an entity, or an Action of up to 4 of those",
                "RMABI001: 'Mods.IBad.ReturnsObject' uses object as a return type, which the host ABI cannot carry: use a number, a bool, a string, an enum, an unmanaged struct, an entity, or an Action of up to 4 of those",
                "RMABI001: 'Mods.IBad.TakesRef' uses a ref parameter, which the host ABI cannot carry: use a number, a bool, a string, an enum, an unmanaged struct, an entity, or an Action of up to 4 of those",
                "RMABI001: 'Mods.IBad.TakesFunc' uses System.Func<int>, which the host ABI cannot carry: use a number, a bool, a string, an enum, an unmanaged struct, an entity, or an Action of up to 4 of those",
                "RMABI001: 'Mods.IBad.TakesObjectCallback' uses System.Action<object>, which the host ABI cannot carry: use a number, a bool, a string, an enum, an unmanaged struct, an entity, or an Action of up to 4 of those",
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
                event System.EventHandler Changed;
            }
            """);

        Assert.Equal(
            [
                "RMABI002: 'Mods.IBad.Send' is overloaded: Lua cannot tell overloads apart, so give each a distinct name",
                "RMABI003: 'Mods.IBad.Count' is a property: an exported interface holds methods, and events that are an Action",
                "RMABI003: 'Mods.IBad.Changed' is a event of type System.EventHandler: an exported event is an Action of up to 4 values that can cross: an exported interface holds methods, and events that are an Action",
            ],
            diagnostics.Select(d => $"{d.Id}: {d.GetMessage()}"));
    }

    [Fact]
    public void A_struct_an_exported_interface_names_goes_into_the_schema_and_one_that_cannot_is_an_error_naming_its_field()
    {
        var (diagnostics, sources, _) = Run("""
            using ReadyM.Abi;
            namespace Mods;
            public enum Mood { Calm }
            public record struct Offer(int Price, float Weight);
            public struct Crate { public Offer Best; public InlineString64 Label; public bool Sealed; public Mood Mood; private long _serial; }
            [SdkExport] public interface IShop { Crate Seal(Crate crate); }
            """);

        Assert.Empty(diagnostics);
        var carried = sources.Single(s => s.HintName == "SdkSchema.Declared.g.cs").SourceText.ToString().Replace("\\\"", "\"");
        Assert.Contains("""{ "name": "Mods.Crate", "fields": [{ "name": "best", "kind": "Mods.Offer" }, { "name": "label", "kind": "str64" }, { "name": "sealed", "kind": "bool" }, { "name": "mood", "kind": "i32" }, { "name": "serial", "kind": "i64" }] }""", carried);
        Assert.Contains("""{ "name": "Mods.Offer", "fields": [{ "name": "price", "kind": "i32" }, { "name": "weight", "kind": "f32" }] }""", carried);

        var (refused, _, _) = Run("""
            using ReadyM.Abi;
            namespace Mods;
            public struct Odd { public int Fine; public char Letter; }
            [SdkExport] public interface IBad { void Take(Odd odd); }
            """);
        Assert.Contains(refused, d => d.GetMessage().Contains("Mods.Odd, whose field Letter is a char: a struct crosses when every field is a number, a bool, an enum of int, an inline string or such a struct"));
    }

    [Fact]
    public void A_valid_interface_beside_an_invalid_one_is_still_generated_and_compiles()
    {
        var (diagnostics, sources, errors) = Run("""
            using ReadyM.Abi;
            namespace Mods;
            [SdkExport] public interface IGood { int Count(); }
            [SdkExport] public interface IBad { void Take(object id); }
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
        Assert.Equal(["SdkDeclaredContracts.g.cs", "SdkFn.g.cs", "SdkProxies.g.cs"], sources.Select(s => s.HintName).Order());

        var contracts = sources.Single(s => s.HintName == "SdkDeclaredContracts.g.cs").SourceText.ToString();
        Assert.Contains("namespace TestMod2", contracts);
        Assert.Contains("    /// <summary>TestMod2.Counter in main.lua: calls reach the mod that provides it, through the host.</summary>\n    public interface ICounter", contracts.ReplaceLineEndings("\n"));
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

    [Fact]
    public void An_internal_interface_is_exported_with_an_internal_proxy_its_own_dispatch_and_a_schema_section_apart()
    {
        var (diagnostics, sources, errors) = Run("""
            using ReadyM.Abi;
            namespace Mods;
            [SdkExport] public interface ILog { void Info(string message); }
            [SdkExport] internal interface IEcs { int ComponentId(string name); }
            """);

        Assert.Empty(diagnostics);
        Assert.Empty(errors);
        var proxies = sources.Single(s => s.HintName == "SdkProxies.g.cs").SourceText.ToString();
        Assert.Contains("internal sealed unsafe class IEcsProxy : global::Mods.IEcs", proxies);
        Assert.Contains("public sealed unsafe class ILogProxy : global::Mods.ILog", proxies);
        Assert.Contains("Contracts => new global::System.Type[] { typeof(global::Mods.IEcs), typeof(global::Mods.ILog) }", proxies);

        var exports = sources.Single(s => s.HintName == "SdkExports.g.cs").SourceText.ToString();
        Assert.Contains("RmDispatch> Build(global::Mods.ILog @log)", exports);
        Assert.Contains("internal static global::System.Collections.Generic.Dictionary<ulong, global::ReadyM.Abi.RmDispatch> For(global::Mods.IEcs @ecs)", exports);

        var schema = sources.Single(s => s.HintName == "SdkSchema.g.cs").SourceText.ToString().ReplaceLineEndings("\n");
        Assert.Contains("return {\n  log = {", schema);
        Assert.Contains("  __internal = {\n    ecs = {\n      component_id = { fn = 0x", schema);
    }

    // The XML docs a compilation wrote, by member id, as the compiler reads them beside a referenced dll
    private sealed class XmlDocs(byte[] xml) : DocumentationProvider
    {
        private readonly Dictionary<string, string> _members = System.Xml.Linq.XDocument.Load(new MemoryStream(xml)).Descendants("member")
            .ToDictionary(m => (string)m.Attribute("name")!, m => m.ToString());

        protected override string GetDocumentationForSymbol(string documentationMemberID, System.Globalization.CultureInfo preferredCulture, CancellationToken cancellationToken = default) =>
            _members.GetValueOrDefault(documentationMemberID, "");

        public override bool Equals(object? obj) => ReferenceEquals(this, obj);
        public override int GetHashCode() => _members.Count;
    }

    // A provider mod built with the generator, as metadata with its XML docs, as a consumer references it
    private static (MetadataReference Reference, string Fn) Provider(string name, string source)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path))
            .Append(MetadataReference.CreateFromFile(typeof(SdkExportAttribute).Assembly.Location));
        Compilation compilation = CSharpCompilation.Create(name,
            [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(documentationMode: DocumentationMode.Diagnose))],
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
        CSharpGeneratorDriver.Create(new SdkExportGenerator()).RunGeneratorsAndUpdateCompilation(compilation, out compilation, out _);

        using var pe = new MemoryStream();
        using var xml = new MemoryStream();
        var result = compilation.Emit(pe, xmlDocumentationStream: xml);
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));
        var fn = compilation.SyntaxTrees.Single(t => t.FilePath.EndsWith("SdkFn.g.cs")).ToString();
        return (MetadataReference.CreateFromImage(pe.ToArray(), documentation: new XmlDocs(xml.ToArray())), fn);
    }

    [Fact]
    public void An_aliased_mods_exports_are_copied_with_their_docs_and_ids_and_an_unaliased_reference_is_left_alone()
    {
        var (greeter, greeterFn) = Provider("OtherMod", """
            using ReadyM.Abi;
            namespace OtherMod;
            [SdkExport] public interface IGreeter
            {
                /// <summary>A greeting for the name.</summary>
                string Greet(string name);
                int Greeted();
            }
            public sealed class Greeter : IGreeter { public string Greet(string name) => name; public int Greeted() => 0; }
            """);
        var (plain, _) = Provider("PlainLibrary", "using ReadyM.Abi; namespace PlainLibrary; [SdkExport] public interface IPlain { void Ping(); }");

        var compilation = CSharpCompilation.Create("Consumer",
            [CSharpSyntaxTree.ParseText("namespace Consumer; public sealed class Fan(OtherMod.IGreeter greeter) { public string Hi() => greeter.Greet(\"fan\"); }")],
            ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path))
                .Append(MetadataReference.CreateFromFile(typeof(SdkExportAttribute).Assembly.Location))
                .Append(greeter.WithAliases(["OtherMod"]))
                .Append(plain),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
        var driver = CSharpGeneratorDriver.Create(new SdkExportGenerator()).RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
        var sources = driver.GetRunResult().Results.Single().GeneratedSources;

        Assert.Empty(output.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning));
        Assert.Equal(["SdkDeclaredContracts.g.cs", "SdkFn.g.cs", "SdkProxies.g.cs"], sources.Select(s => s.HintName).Order());
        var declared = sources.Single(s => s.HintName == "SdkDeclaredContracts.g.cs").SourceText.ToString();
        Assert.Contains("    /// <summary>OtherMod.IGreeter of OtherMod: calls reach the mod that provides it, through the host.</summary>", declared);
        Assert.Contains("        /// A greeting for the name.", declared);
        Assert.Contains("        string Greet(string @name);", declared);
        Assert.DoesNotContain("IPlain", string.Concat(sources.Select(s => s.SourceText.ToString())));

        // The copy calls by the ids the provider dispatches on
        var consumerFn = sources.Single(s => s.HintName == "SdkFn.g.cs").SourceText.ToString();
        Assert.Equal(Constants(greeterFn), Constants(consumerFn));
    }

    private static string[] Constants(string sdkFn) =>
        [.. sdkFn.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("public const ulong", StringComparison.Ordinal))];

    [Fact]
    public void A_declaration_that_cannot_be_used_is_RMABI005_at_its_file_and_line_and_a_project_without_the_SDK_gets_no_types()
    {
        var (diagnostics, sources, errors) = Run(
            "namespace Mods; public class Nothing;",
            new LuaFile("/mods/Mine/server/main.lua", """
                readym.shape("Mine.Flag", { at = "Theirs.Vector3", who = "Nobody.Player" })
                readym.shape("Mine.Bad", { x = "table" })
                readym.shape("Theirs.Thing", { x = "u8" })
                """),
            new LuaFile("/mods/Theirs/server/shapes.json", """
                { "structs": [ { "name": "Theirs.Vector3", "fields": [ { "name": "x", "kind": "f32" } ] } ],
                  "shapes": [ { "name": "Theirs.Thing", "fields": [] } ] }
                """),
            new LuaFile("/mods/Theirs/server/notes.json", """{ "shapes": [ { "name": "Ignored.Thing", "fields": [ { "name": "x", "kind": "table" } ] } ] }"""));

        Assert.Equal(
            [
                "main.lua(2): main.lua:2: Shape Mine.Bad: field x is \"table\", which is nothing a field can hold: use bool, i8, u8, i16, u16, i32, u32, i64, u64, f32, f64, string, str64, str256, or the dotted name of a struct or an enum",
                "main.lua(1): main.lua:1: Shape Mine.Flag: field who is a Nobody.Player, a type nothing here declares: list the Lua entry file or the shapes.json of the mod that declares it as an AdditionalFiles item of this project, or reference its C# project with an alias",
                "shapes.json(2): shapes.json:2: The shape Theirs.Thing is declared twice",
            ],
            diagnostics.Select(d => $"{Path.GetFileName(d.Location.GetLineSpan().Path)}({d.Location.GetLineSpan().StartLinePosition.Line + 1}): {d.GetMessage()}"));
        Assert.All(diagnostics, d => Assert.Equal("RMABI005", d.Id));

        // The driver's compilation references no SDK, so the shapes that could be read have no types to be: nothing is emitted
        Assert.DoesNotContain(sources, source => source.HintName == "SdkShapes.g.cs");
        Assert.Empty(errors);
    }
}
