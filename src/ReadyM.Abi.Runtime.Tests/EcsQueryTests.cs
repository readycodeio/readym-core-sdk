using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ReadyM.Abi;
using ReadyM.Abi.Runtime.CoreClr;
using ReadyM.Abi.Server;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.SDK.Archetypes.Core;
using ReadyM.SDK.Server.Entities;

namespace ReadyM.Abi.Runtime.Tests;

// A C# mod reading the ECS through the ABI with the SDK it has in 1.0: its entry built from a container that holds every
// contract's proxy, the SDK's entities and the mod's own class; a query over a core shape through the generated view;
// and what the slice leaves out refusing by name, a write to an indexed component among it.
[Collection(nameof(FakeHost))]
public sealed unsafe class EcsQueryTests : IDisposable
{
    private readonly FakeHost _host = new();
    private readonly RmRuntimeApi* _cs = (RmRuntimeApi*)CoreClrRuntime.GetRuntimeApi();
    private readonly string _root = Path.Combine(Path.GetTempPath(), "abi-ecs-tests", Guid.NewGuid().ToString("N"));

    public EcsQueryTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        _host.Dispose();
        try { Directory.Delete(_root, true); } catch (IOException) { /* a loaded assembly can hold its file for a moment */ }
    }

    private string Emit(string name, string source)
    {
        var folder = Path.Combine(_root, name);
        Directory.CreateDirectory(folder);
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Concat(new[] { typeof(IAbiMod), typeof(RmStatus), typeof(IEntities), typeof(Cell), typeof(PlayerId), typeof(CellScopeComponent), typeof(Friflo.Engine.ECS.RawEntity) }
                .Select(t => t.Assembly.Location))
            .Distinct()
            .Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(source)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
        var result = compilation.Emit(Path.Combine(folder, name + ".dll"));
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));
        return folder;
    }

    private static CellScopeComponent CellOf(string cell, ushort master)
        => new() { FullCellId = new FullCellId(FullAreaId.InMain(new AreaId("Tamriel")), new CellId(cell)), MasterClient = Player(master) };

    // PlayerId keeps its constructor to the relay: it wraps one unsigned 16-bit id
    private static PlayerId Player(ushort id) => System.Runtime.CompilerServices.Unsafe.As<ushort, PlayerId>(ref id);

    [Fact]
    public void A_mod_queries_a_core_shape_through_the_SDK_from_a_class_of_its_own()
    {
        _host.Ecs.Add(typeof(CellScopeComponent).FullName!, CellOf("Anvil", 3), CellOf("Bruma", 4));
        var folder = Emit("Cells", """
            using ReadyM.Abi.Server;
            using ReadyM.Api.DI;
            using ReadyM.Api.Idents;
            using ReadyM.SDK.Archetypes.Core;
            using ReadyM.SDK.Server.Entities;

            public sealed class CellReport(ILog log, IEntities entities)
            {
                public void Log()
                {
                    foreach (var cell in entities.Query<Cell>())
                        log.Info($"{cell.FullCellId.CellId} mastered by {cell.MasterClient}");
                }
            }

            public sealed class CellsMod(CellReport report) : IAbiMod
            {
                private static void Register(IDependencyRegistrar services) => services.RegisterSingleton<CellReport>();
                public void Start() => report.Log();
                public void Update() => report.Log();
            }
            """);

        var (instance, code, message) = _host.Create(_cs, "Test.Cells", folder, entry: null);
        Assert.True(instance != 0, $"{code}: {message}");
        Assert.Equal((RmStatus.Ok, ""), _host.Phase(_cs, instance, RmPhase.Start));
        Assert.Equal((RmStatus.Ok, ""), _host.Phase(_cs, instance, RmPhase.Update));

        string[] once = [$"{new CellId("Anvil")} mastered by {Player(3)}", $"{new CellId("Bruma")} mastered by {Player(4)}"];
        Assert.Equal([.. once, .. once], _host.Log.Lines);
        Assert.Equal(2, _host.Ecs.Queries);   // one host call per query, whatever it matches
        _host.Destroy(_cs, instance);
    }

    [Fact]
    public void What_the_slice_leaves_out_refuses_by_name_and_an_unknown_component_names_its_type()
    {
        var cells = _host.Ecs.Add(typeof(CellScopeComponent).FullName!, CellOf("Anvil", 3));
        var folder = Emit("Eager", """
            using ReadyM.Abi.Server;
            using ReadyM.Api.Idents;
            using ReadyM.SDK.Archetypes.Core;
            using ReadyM.SDK.Server.Entities;

            public sealed class EagerMod(ILog log, IEntities entities) : IAbiMod
            {
                public void Start()
                {
                    try { entities.Create<Cell>(); } catch (System.NotSupportedException e) { log.Info(e.Message); }

                    // The cell's component is indexed: its write moves it in the host's index, which is not exported yet
                    foreach (var cell in entities.Query<Cell>())
                    {
                        try { cell.MasterClient = PlayerId.Server; } catch (System.NotSupportedException e) { log.Info(e.Message); }
                    }
                }

                public void Update()
                {
                    foreach (var world in entities.Query<World>()) { }
                }
            }
            """);

        var (instance, code, message) = _host.Create(_cs, "Test.Eager", folder, entry: null);
        Assert.True(instance != 0, $"{code}: {message}");
        _host.Phase(_cs, instance, RmPhase.Start);
        var (status, error) = _host.Phase(_cs, instance, RmPhase.Update);

        Assert.Equal(
            [
                "Creating an entity is not available to SDK 2.0 mods yet: this server's host ABI exports queries, reads and deletes only.",
                "Writing an indexed value is not available to SDK 2.0 mods yet: this server's host ABI exports queries, reads and deletes only.",
            ],
            _host.Log.Lines);
        Assert.True(cells[0].MasterClient == Player(3));   // the refused write changed nothing
        Assert.Equal(RmStatus.Error, status);
        Assert.StartsWith("InvalidOperationException: This server knows no component ReadyM.", error);
        _host.Destroy(_cs, instance);
    }

    [Fact]
    public void A_delete_inside_a_query_is_deferred_by_the_host_and_the_entity_reads_as_gone_at_once()
    {
        _host.Ecs.Add(typeof(CellScopeComponent).FullName!, CellOf("Anvil", 3), CellOf("Bruma", 4), CellOf("Cheydinhal", 5));
        var folder = Emit("Reaper", """
            using ReadyM.Abi.Server;
            using ReadyM.SDK.Archetypes;
            using ReadyM.SDK.Archetypes.Core;
            using ReadyM.SDK.Server.Entities;

            public sealed class ReaperMod(ILog log, IEntities entities) : IAbiMod
            {
                public void Start()
                {
                    foreach (var cell in entities.Query<Cell>())
                    {
                        var first = cell.FullCellId.CellId.ToString() == "CellId[Anvil]";
                        if (first)
                            log.Info($"deleted {entities.Delete(cell)}, again {entities.Delete(cell)}, valid {cell.IsValid()}");
                        else
                            log.Info($"still walking {cell.FullCellId.CellId}");   // the rows have not moved under the loop
                    }
                }

                public void Update()
                {
                    var left = 0;
                    foreach (var cell in entities.Query<Cell>())
                        left++;
                    log.Info($"{left} left");
                }
            }
            """);

        var (instance, code, message) = _host.Create(_cs, "Test.Reaper", folder, entry: null);
        Assert.True(instance != 0, $"{code}: {message}");
        Assert.Equal((RmStatus.Ok, ""), _host.Phase(_cs, instance, RmPhase.Start));
        Assert.Equal((RmStatus.Ok, ""), _host.Phase(_cs, instance, RmPhase.Update));

        Assert.Equal(
            ["deleted True, again False, valid False", $"still walking {new CellId("Bruma")}", $"still walking {new CellId("Cheydinhal")}", "2 left"],
            _host.Log.Lines);
        Assert.Equal(["delete deferred", "delete applied"], _host.Ecs.Calls);
        Assert.Equal(0, _host.Ecs.OpenQueries);
        _host.Destroy(_cs, instance);
    }
}
