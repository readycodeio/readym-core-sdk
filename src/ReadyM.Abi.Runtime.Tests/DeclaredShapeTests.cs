using System.Runtime.InteropServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using ReadyM.Abi;
using ReadyM.Abi.Generators;
using ReadyM.Abi.LuaContracts;
using ReadyM.Abi.Runtime.CoreClr;
using ReadyM.Abi.Server;
using ReadyM.SDK.Archetypes.Core;
using ReadyM.SDK.Server.Entities;

namespace ReadyM.Abi.Runtime.Tests;

// A C# mod using a shape another mod declared in Lua: built with the generator over that mod's entry file, as a real
// mod is, and loaded through the C# runtime. Its types read and write the host's memory; it binds each field by name
// when it loads, so a shape that gained fields still fits and one that lost or changed a field refuses the mod.
[Collection(nameof(FakeHost))]
public sealed unsafe class DeclaredShapeTests : IDisposable
{
    private sealed class DeclaringFile(string path, string text) : AdditionalText
    {
        public override string Path => path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Vector3
    {
        public float X, Y, Z;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Marker
    {
        public uint Name;
        public Vector3 At;
    }

    // What the layout rule gives the declaration below
    [StructLayout(LayoutKind.Sequential)]
    private struct BannerRow
    {
        public int Team;
        public byte Raised;
        public uint Label;
        public double Weight;
        public Vector3 Position;
        public Marker Marker;
    }

    private const string Types = """
        readym.struct("Test.Vector3", { x = "f32", y = "f32", z = "f32" })
        readym.struct("Test.Marker", { name = "string", at = "Test.Vector3" })
        readym.enum("Test.Team", { red = 1, blue = 2 })
        """;

    private const string Declarations = Types + """

        readym.shape("Test.Banner", { team = "Test.Team", raised = "bool", label = "string", weight = "f64", position = "Test.Vector3", marker = "Test.Marker" })
        """;

    private readonly FakeHost _host = new();
    private readonly RmRuntimeApi* _cs = (RmRuntimeApi*)CoreClrRuntime.GetRuntimeApi();
    private readonly string _root = Path.Combine(Path.GetTempPath(), "abi-declared-tests", Guid.NewGuid().ToString("N"));

    public DeclaredShapeTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        _host.Dispose();
        try { Directory.Delete(_root, true); } catch (IOException) { /* a loaded assembly can hold its file for a moment */ }
    }

    // The mod's build: its source and the declaring mod's entry file through the generator, as a project listing that
    // file as an AdditionalFiles item has it
    private string Build(string name, string source, string declarations)
    {
        var folder = Path.Combine(_root, name);
        Directory.CreateDirectory(folder);
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Concat(new[] { typeof(IAbiMod), typeof(RmStatus), typeof(IEntities), typeof(Cell), typeof(Friflo.Engine.ECS.RawEntity) }.Select(t => t.Assembly.Location))
            .Distinct()
            .Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(source)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));

        CSharpGeneratorDriver.Create([new SdkExportGenerator().AsSourceGenerator()], additionalTexts: [new DeclaringFile("/mods/Declaring/server/main.lua", declarations)])
            .RunGeneratorsAndUpdateCompilation(compilation, out var generated, out var diagnostics);
        Assert.Empty(diagnostics);

        var result = generated.Emit(Path.Combine(folder, name + ".dll"));
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));
        return folder;
    }

    // What the server holds: the shape as its declaring mod has it now, which need not be what a mod was built against
    private nint Serve(string declarations)
    {
        var schema = LuaSchemaParser.Parse(declarations, out var errors);
        Assert.Empty(errors);
        var types = SchemaTypes.Resolve([schema], out var problems);
        Assert.Empty(problems);
        return _host.Ecs.DeclareShape(schema.Shapes.Single(), types).Data;
    }

    private const string BannerMod = """
        using ReadyM.Abi.Server;
        using ReadyM.SDK.Server.Entities;
        using Test;

        public sealed class BannerMod(ILog log, IEntities entities) : IAbiMod
        {
            private Banner _kept;

            public void Start()
            {
                var banner = entities.Create<Banner>();
                banner.Team = Team.Blue;
                banner.Raised = true;
                banner.Label = "Planted by C#";
                banner.Weight = 2.5;
                banner.Position = new Vector3 { X = 4, Y = 5, Z = 6 };
                banner.Marker = new Marker { Name = "gate", At = new Vector3 { Z = 9 } };
                log.Info($"{banner.Team} {banner.Raised} '{banner.Label}' {(int)banner.Position.Y} '{banner.Marker.Name}' {(int)banner.Marker.At.Z} {banner.IsValid}");

                var second = entities.Create<Banner>();
                second.Team = Team.Red;
                log.Info($"{second.Team} {second.Raised} '{second.Label}' '{second.Marker.Name}'");

                foreach (var each in entities.Query<Banner>())
                {
                    log.Info($"row {each.Team} '{each.Label}'");
                    each.Weight += 10;
                    if (each.Team == Team.Red)
                    {
                        each.Label = "second";
                        _kept = each.Keep();
                    }
                }

                _kept.Raised = true;
                log.Info($"kept '{_kept.Label}' {(int)_kept.Weight}");
            }

            public void Update()
            {
                foreach (var each in entities.Query<Banner>())
                {
                    if (each.Team == Team.Blue)
                        log.Info($"deleted {entities.Delete(each)}");
                }

                var left = 0;
                foreach (var each in entities.Query<Banner>())
                    left++;
                log.Info($"{left} left, kept is valid: {_kept.IsValid}");
            }
        }
        """;

    [Fact]
    public void A_C_sharp_mod_creates_queries_reads_and_writes_a_shape_a_lua_mod_declares_through_generated_types()
    {
        var rows = (BannerRow*)Serve(Declarations);
        var folder = Build("Banners", BannerMod, Declarations);

        var (instance, code, message) = _host.Create(_cs, "Test.Banners", folder, entry: null);
        Assert.True(instance != 0, $"{code}: {message}");
        Assert.Equal((RmStatus.Ok, ""), _host.Phase(_cs, instance, RmPhase.Start));

        Assert.Equal(
            [
                "Blue True 'Planted by C#' 5 'gate' 9 True",
                "Red False '' ''",
                "row Blue 'Planted by C#'", "row Red ''",
                "kept 'second' 10",
            ],
            _host.Log.Lines);

        // The same bytes, read as the struct the layout rule describes
        Assert.Equal(sizeof(BannerRow), _host.Ecs.ShapeSize("Test.Banner"));
        Assert.Equal((2, (byte)1, "Planted by C#", 12.5), (rows[0].Team, rows[0].Raised, _host.Ecs.TextOf((int)rows[0].Label), rows[0].Weight));
        Assert.Equal((4f, 5f, 6f), (rows[0].Position.X, rows[0].Position.Y, rows[0].Position.Z));
        Assert.Equal(("gate", 0f, 9f), (_host.Ecs.TextOf((int)rows[0].Marker.Name), rows[0].Marker.At.X, rows[0].Marker.At.Z));
        Assert.Equal((1, (byte)1, "second", 10.0), (rows[1].Team, rows[1].Raised, _host.Ecs.TextOf((int)rows[1].Label), rows[1].Weight));
        Assert.Equal(1, _host.Ecs.Queries);   // the foreach walked chunks: one host call for the query

        _host.Log.Lines.Clear();
        Assert.Equal((RmStatus.Ok, ""), _host.Phase(_cs, instance, RmPhase.Update));
        Assert.Equal(["deleted True", "1 left, kept is valid: True"], _host.Log.Lines);
        _host.Destroy(_cs, instance);
    }

    [Fact]
    public void A_shape_that_gained_fields_since_the_mod_was_built_still_fits_because_fields_are_bound_by_name()
    {
        // The declaring mod has since added a field before the others and one after: every offset and the stride moved
        var served = Types + """

            readym.shape("Test.Banner", { added_first = "i64", team = "Test.Team", raised = "bool", label = "string", weight = "f64", position = "Test.Vector3", marker = "Test.Marker", added_last = "u8" })
            """;
        var rows = (byte*)Serve(served);
        var folder = Build("Older", BannerMod, Declarations);

        var (instance, code, message) = _host.Create(_cs, "Test.Older", folder, entry: null);
        Assert.True(instance != 0, $"{code}: {message}");
        Assert.Equal((RmStatus.Ok, ""), _host.Phase(_cs, instance, RmPhase.Start));

        Assert.Equal(
            [
                "Blue True 'Planted by C#' 5 'gate' 9 True",
                "Red False '' ''",
                "row Blue 'Planted by C#'", "row Red ''",
                "kept 'second' 10",
            ],
            _host.Log.Lines);

        var stride = _host.Ecs.ShapeSize("Test.Banner");
        Assert.True(stride > sizeof(BannerRow));
        T At<T>(int row, string field) where T : unmanaged => *(T*)(rows + row * stride + _host.Ecs.FieldOffset("Test.Banner", field));
        Assert.Equal((0L, 2, 12.5, 6f), (At<long>(0, "added_first"), At<int>(0, "team"), At<double>(0, "weight"), At<Vector3>(0, "position").Z));
        Assert.Equal((0L, 1, 10.0, (byte)1), (At<long>(1, "added_first"), At<int>(1, "team"), At<double>(1, "weight"), At<byte>(1, "raised")));
        Assert.Equal("second", _host.Ecs.TextOf((int)At<uint>(1, "label")));
        _host.Destroy(_cs, instance);
    }

    [Fact]
    public void A_foreach_over_a_declared_shape_walks_chunks_even_where_the_shapes_namespace_is_not_imported()
    {
        var rows = (BannerRow*)Serve(Declarations);
        // No "using Test": the chunk enumerator is found beside the SDK's own, not through the shape's namespace
        var folder = Build("Walker", """
            using ReadyM.Abi.Server;
            using ReadyM.SDK.Server.Entities;

            public sealed class WalkerMod(ILog log, IEntities entities) : IAbiMod
            {
                public void Start()
                {
                    for (var i = 1; i <= 3; i++)
                        entities.Create<Test.Banner>();
                }

                public void Update()
                {
                    var sum = 0;
                    foreach (var each in entities.Query<Test.Banner>())
                        sum += (int)each.Team;
                    log.Info($"sum {sum}");
                }
            }
            """, Declarations);

        var (instance, code, message) = _host.Create(_cs, "Test.Walker", folder, entry: null);
        Assert.True(instance != 0, $"{code}: {message}");
        Assert.Equal((RmStatus.Ok, ""), _host.Phase(_cs, instance, RmPhase.Start));
        for (var i = 0; i < 3; i++)
            rows[i].Team = i + 1;
        var locatesBefore = _host.Ecs.Locates;

        Assert.Equal((RmStatus.Ok, ""), _host.Phase(_cs, instance, RmPhase.Update));

        Assert.Equal(["sum 6"], _host.Log.Lines);
        Assert.Equal(locatesBefore, _host.Ecs.Locates);   // no entity was asked for one by one
        _host.Destroy(_cs, instance);
    }

    [Theory]
    [InlineData(
        """readym.shape("Test.Banner", { team = "Test.Team", raised = "bool", label = "string", weight = "f64", position = "Test.Vector3" })""",
        "Refused uses the field marker of Test.Banner, which the shape no longer has: rebuild Refused against its current declaration.")]
    [InlineData(
        """readym.shape("Test.Banner", { team = "Test.Team", raised = "bool", label = "string", weight = "f32", position = "Test.Vector3", marker = "Test.Marker" })""",
        "Refused was built against another type of the field weight of Test.Banner than this server holds: rebuild Refused against its current declaration.")]
    [InlineData(
        """readym.shape("Test.Banner", { team = "i32", raised = "bool", label = "string", weight = "f64", position = "Test.Vector3", marker = "Test.Marker" })""",
        "Refused was built against another type of the field team of Test.Banner than this server holds: rebuild Refused against its current declaration.")]
    [InlineData(
        """readym.shape("Test.Other", { team = "i32" })""",
        "Refused uses the shape Test.Banner, which no mod on this server declares: install the mod that declares it, or rebuild Refused against its current declarations.")]
    public void A_mod_built_against_a_field_that_is_gone_or_has_another_type_is_refused_when_it_is_created(string servedShape, string expected)
    {
        Serve(Types + "\n" + servedShape);
        var folder = Build("Refused", BannerMod, Declarations);

        var (instance, _, message) = _host.Create(_cs, "Test.Refused", folder, entry: null);

        Assert.Equal(0, instance);
        Assert.Contains(expected, message);
    }

    [Fact]
    public void A_struct_that_changed_refuses_the_mod_since_its_bytes_are_laid_out_at_build_time()
    {
        Serve("""
            readym.struct("Test.Vector3", { x = "f32", y = "f32", z = "f32", w = "f32" })
            readym.struct("Test.Marker", { name = "string", at = "Test.Vector3" })
            readym.enum("Test.Team", { red = 1, blue = 2, green = 3 })
            readym.shape("Test.Banner", { team = "Test.Team", raised = "bool", label = "string", weight = "f64", position = "Test.Vector3", marker = "Test.Marker" })
            """);
        var folder = Build("Refused", BannerMod, Declarations);

        var (instance, _, message) = _host.Create(_cs, "Test.Refused", folder, entry: null);

        Assert.Equal(0, instance);
        // The new enum value alone would have been fine: team is not what is named
        Assert.Contains("Refused was built against another type of the field position of Test.Banner than this server holds", message);
    }
}
