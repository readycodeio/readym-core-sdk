using System.Runtime.CompilerServices;
using System.Collections.Immutable;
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

// A C# mod declaring an exported shape with the SDK's attributes: the generator reads them into the schema, carries the
// schema in the assembly, and completes the author's partial structs through the same back end another mod's shape goes
// through. The server here holds exactly what the built assembly says it declares.
[Collection(nameof(FakeHost))]
public sealed unsafe class CSharpFrontEndTests : IDisposable
{
    private sealed class Listed(string path, string text) : AdditionalText
    {
        public override string Path => path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
    }

    private readonly FakeHost _host = new();
    private readonly RmRuntimeApi* _cs = (RmRuntimeApi*)CoreClrRuntime.GetRuntimeApi();
    private readonly string _root = Path.Combine(Path.GetTempPath(), "abi-front-end-tests", Guid.NewGuid().ToString("N"));

    public CSharpFrontEndTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        _host.Dispose();
        try { Directory.Delete(_root, true); } catch (IOException) { /* a loaded assembly can hold its file for a moment */ }
    }

    // A mod's build: its source through the generator, with the files it lists and the mods it references by alias
    private (string Folder, string Assembly, ImmutableArray<Diagnostic> Diagnostics, string? Schema) Build(
        string name, string source, (string Path, string Text)[]? listed = null, (string Alias, string Assembly)[]? aliased = null, bool mustBuild = true)
    {
        var folder = Path.Combine(_root, name);
        Directory.CreateDirectory(folder);
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Concat(new[] { typeof(IAbiMod), typeof(RmStatus), typeof(IEntities), typeof(Cell), typeof(Friflo.Engine.ECS.RawEntity) }.Select(t => t.Assembly.Location))
            .Distinct()
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .Concat((aliased ?? []).Select(a => MetadataReference.CreateFromFile(a.Assembly, new MetadataReferenceProperties(aliases: [a.Alias]))));
        var compilation = CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(source)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));

        CSharpGeneratorDriver.Create([new SdkExportGenerator().AsSourceGenerator()], additionalTexts: [.. (listed ?? []).Select(l => new Listed(l.Path, l.Text))])
            .RunGeneratorsAndUpdateCompilation(compilation, out var generated, out var diagnostics);

        var assembly = Path.Combine(folder, name + ".dll");
        if (mustBuild)
        {
            Assert.Empty(diagnostics);
            var result = generated.Emit(assembly);
            Assert.True(result.Success, string.Join("\n", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        }

        var schema = generated.Assembly.GetAttributes().FirstOrDefault(a => a.AttributeClass?.Name == "SdkSchemaAttribute")?.ConstructorArguments[0].Value as string;
        return (folder, assembly, diagnostics, schema);
    }

    // The server holds what the mods' builds say they declare, as the relay reads it from their assemblies and files
    private SchemaTypes Serve(params SchemaSet[] sets)
    {
        var types = SchemaTypes.Resolve(sets, out var problems);
        Assert.Empty(problems);
        foreach (var shape in sets.SelectMany(s => s.Shapes))
            _host.Ecs.DeclareShape(shape, types);
        return types;
    }

    private static SchemaSet Read(string? json)
    {
        Assert.NotNull(json);
        var schema = ShapeSchemaJson.Read(json, out var errors);
        Assert.Empty(errors);
        return schema;
    }

    private const string Chests = """
        using System.Numerics;
        using ReadyM.Abi.Server;
        using ReadyM.SDK.Attributes;
        using ReadyM.SDK.Server.Entities;

        namespace Chests;

        public enum Lock { Open = 0, Locked = 1 }

        public struct Size
        {
            public int Width;
            public int Height;
            public HostString Maker;
        }

        [ArchetypeMixin(Replication.None, Exported = true)]
        public readonly partial struct Owned
        {
            public partial string Owner { get; set; }
            public partial int Since { get; set; }
        }

        [Archetype(Exported = true, Networked = false)]
        [Include(typeof(Owned))]
        public readonly partial struct Chest
        {
            public partial int Gold { get; set; }
            public partial Lock Lock { get; set; }
            public partial Size Size { get; set; }
            public partial Vector3 Position { get; set; }
            public partial bool IsSealed { get; set; }
        }

        public sealed class ChestMod(ILog log, IEntities entities) : IAbiMod
        {
            public void Start()
            {
                var chest = entities.Create<Chest>();
                chest.Gold = 100;
                chest.Lock = Lock.Locked;
                chest.Size = new Size { Width = 2, Height = 3, Maker = "Dwemer" };
                chest.Position = new Vector3(1, 2, 3);
                chest.IsSealed = true;
                chest.Owner = "Chests";      // the included mixin's field, on the shape
                chest.Since = 7;
                log.Info($"{chest.Gold} {chest.Lock} {chest.Size.Width}x{chest.Size.Height} by {chest.Size.Maker} at {(int)chest.Position.Y} {chest.IsSealed} owned by {chest.Owner} since {chest.Since}");

                var owned = chest.As<Owned>();
                owned.Since = 8;
                log.Info($"as its mixin: {owned.Owner}, since {chest.Since}, is one: {chest.Is<Owned>()}");
            }

            public void Update()
            {
                foreach (var chest in entities.Query<Chest>())
                    log.Info($"chest of {chest.Owner}: {chest.Gold}");
                foreach (var owned in entities.Query<Owned>())
                    owned.Since++;
            }
        }
        """;

    [StructLayout(LayoutKind.Sequential)]
    private struct ChestRow
    {
        public int Gold;
        public int Lock;
        public int Width, Height;
        public uint Maker;
        public float X, Y, Z;
        public byte IsSealed;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct OwnedRow
    {
        public uint Owner;
        public int Since;
    }

    [Fact]
    public void A_C_sharp_mod_declares_an_exported_shape_with_the_1_0_attributes_and_uses_it_through_its_own_partial_structs()
    {
        var (folder, _, _, json) = Build("Chests", Chests);
        var schema = Read(json);

        // What the front end read: names from the C# full names, fields in snake_case in the order written
        Assert.Equal(["Chests.Chest"], schema.Shapes.Select(s => s.Name));
        Assert.Equal(["gold:i32", "lock:Chests.Lock", "size:Chests.Size", "position:ReadyM.Vector3", "is_sealed:bool"],
            schema.Shapes[0].Fields.Select(f => $"{f.Name}:{ShapeLayout.DeclaredKind(f)}"));
        Assert.Equal([new IncludeSchema("Chests.Owned")], schema.Shapes[0].Includes);
        Assert.Equal(["owner:string", "since:i32"], schema.Mixins.Single().Fields.Select(f => $"{f.Name}:{ShapeLayout.DeclaredKind(f)}"));
        Assert.Equal(["width:i32", "height:i32", "maker:string"], schema.Structs.Single().Fields.Select(f => $"{f.Name}:{ShapeLayout.DeclaredKind(f)}"));
        Assert.Equal([new EnumValue("open", 0), new EnumValue("locked", 1)], schema.Enums.Single().Values);

        Serve(schema);
        var (instance, code, message) = _host.Create(_cs, "Test.Chests", folder, entry: null);
        Assert.True(instance != 0, $"{code}: {message}");
        Assert.Equal((RmStatus.Ok, ""), _host.Phase(_cs, instance, RmPhase.Start));
        Assert.Equal((RmStatus.Ok, ""), _host.Phase(_cs, instance, RmPhase.Update));

        Assert.Equal(
            [
                "100 Locked 2x3 by Dwemer at 2 True owned by Chests since 7",
                "as its mixin: Chests, since 8, is one: True",
                "chest of Chests: 100",
            ],
            _host.Log.Lines);

        // The same bytes, in the two components the server holds for the shape
        var chest = (ChestRow*)_host.Ecs.ColumnOf("Chests.Chest", "Chests.Chest");
        var owned = (OwnedRow*)_host.Ecs.ColumnOf("Chests.Chest", "Chests.Owned");
        Assert.Equal((100, 1, 2, 3, "Dwemer", 2f, (byte)1), (chest->Gold, chest->Lock, chest->Width, chest->Height, _host.Ecs.TextOf((int)chest->Maker), chest->Y, chest->IsSealed));
        Assert.Equal(("Chests", 9), (_host.Ecs.TextOf((int)owned->Owner), owned->Since));   // the query by the mixin raised it
        _host.Destroy(_cs, instance);
    }

    [Fact]
    public void Another_C_sharp_mod_gets_the_types_from_an_aliased_reference_and_a_lua_shape_includes_the_C_sharp_mixin()
    {
        var chests = Build("Chests", Chests);
        const string lua = """readym.shape("Vaults.Vault", { "Chests.Owned", depth = "i32" })""";
        var (folder, _, _, own) = Build("Vaults", """
            extern alias ChestsMod;
            using ReadyM.Abi.Server;
            using ReadyM.SDK.Server.Entities;
            using Chests;      // this assembly's own copy, written from the other mod's schema

            public sealed class VaultMod(ILog log, IEntities entities) : IAbiMod
            {
                public void Start()
                {
                    var chest = entities.Create<Chest>();
                    chest.Gold = 5;
                    chest.Lock = Lock.Locked;
                    chest.Owner = "Vaults";
                    chest.Size = new Size { Width = 1, Height = 1, Maker = "Ayleid" };
                    var vault = entities.Create<Vaults.Vault>();
                    vault.Depth = 30;
                    vault.Owner = "the Count";
                }

                public void Update()
                {
                    foreach (var chest in entities.Query<Chest>())
                        log.Info($"{chest.Gold} {chest.Lock} {chest.Size.Maker} {chest.Owner}");
                    // Every shape that includes the mixin, whichever mod and language declared it
                    foreach (var owned in entities.Query<Owned>())
                        log.Info($"owned by {owned.Owner}");
                }
            }
            """,
            listed: [("/mods/Vaults/server/main.lua", lua)],
            aliased: [("ChestsMod", chests.Assembly)]);

        Assert.Null(own);   // it declares nothing in C#: what it uses is another's
        Serve(Read(chests.Schema), LuaSchemaParser.Parse(lua, out _));
        var (instance, code, message) = _host.Create(_cs, "Test.Vaults", folder, entry: null);
        Assert.True(instance != 0, $"{code}: {message}");
        Assert.Equal((RmStatus.Ok, ""), _host.Phase(_cs, instance, RmPhase.Start));
        Assert.Equal((RmStatus.Ok, ""), _host.Phase(_cs, instance, RmPhase.Update));

        Assert.Equal(["5 Locked Ayleid Vaults", "owned by Vaults", "owned by the Count"], _host.Log.Lines);
        _host.Destroy(_cs, instance);
    }

    [Fact]
    public void What_an_exported_shape_cannot_hold_or_say_is_RMABI006_where_it_is_written_and_an_unexported_one_is_left_alone()
    {
        var (_, _, diagnostics, schema) = Build("Bad", """
            using System.Collections.Generic;
            using ReadyM.SDK.Attributes;

            namespace Bad;

            public class Reference;
            public enum Small : byte { A }
            public struct Hidden { public int Seen; private int _unseen; }
            public struct Texts { public string Name; }

            public struct Marker : Friflo.Engine.ECS.ITag;

            [Archetype(Exported = true)]
            [Tag(typeof(Marker))]
            public readonly partial struct Networked { public partial int X { get; set; } }

            [ArchetypeMixin(Replication.OwnershipBased, Exported = true)]
            public readonly partial struct Replicated { public partial int X { get; set; } }

            [Archetype(Exported = true, Networked = false)]
            public readonly partial struct Fields
            {
                public partial Reference Reference { get; set; }
                public partial List<int> List { get; set; }
                public partial Small Small { get; set; }
                public partial Hidden Hidden { get; set; }
                public partial Texts Texts { get; set; }
                public partial string? Maybe { get; set; }
                public partial int ReadOnly { get; }
                [Index] public partial float Weight { get; set; }
            }

            // Not exported: a 1.0 shape, which is not this generator's to read or to complete
            [Archetype(Networked = false)]
            public readonly partial struct Private { public partial Reference Anything { get; set; } }
            """, mustBuild: false);

        Assert.Equal(
            [
                "Bad.Networked: an exported shape cannot be networked yet: state Networked = false",
                "Bad.Networked: [Tag] is not available on an exported shape yet",
                "Bad.Fields.Reference: Bad.Reference is a class, which the server cannot hold: an exported shape holds numbers, bools, strings, enums and structs of those",
                "Bad.Fields.List: System.Collections.Generic.List<int> is nothing an exported shape can hold: use a number, bool, string, an enum, or a struct of those declared in a namespace",
                "Bad.Fields.Small: the enum Bad.Small is not backed by int, which every exported enum is",
                "Bad.Fields.Hidden: the struct Bad.Hidden holds _unseen out of sight: every field of an exported struct is a public field, and it has no property that stores",
                "Bad.Fields.Texts: in the struct Bad.Texts, Name: a struct holds text as HostString, which is the identifier the server keeps",
                "Bad.Fields.Maybe: a string of an exported shape is never null: declare it as string",
                "Bad.Fields.ReadOnly: a field of an exported shape is a partial property with get and set",
                "Bad.Replicated: an exported mixin cannot be replicated yet: declare it with Replication.None",
            ],
            diagnostics.Select(d => d.GetMessage()).Take(10));
        Assert.All(diagnostics.Take(10), d => Assert.Equal("RMABI006", d.Id));
        Assert.Null(schema);   // a declaration with a problem is left out whole, so this assembly carries none
    }

    private const string Vaults = """
        using ReadyM.Abi.Server;
        using ReadyM.SDK.Attributes;
        using ReadyM.SDK.Server.Entities;

        namespace Vaults;

        [ArchetypeMixin(Replication.None, Exported = true)]
        public readonly partial struct Sealed
        {
            [Index] public partial string Seal { get; set; }
        }

        // Any number of fields indexed, each on its own
        [Archetype(Exported = true, Networked = false)]
        [Include(typeof(Sealed))]
        public readonly partial struct Vault
        {
            [Index] public partial int Serial { get; set; }
            [Index] public partial string Tag { get; set; }
            public partial int Gold { get; set; }
        }

        // Built on a vault: it holds what a vault holds, and is one to a query
        [Archetype(Exported = true, Networked = false)]
        [IncludeArchetype(typeof(Vault))]
        public readonly partial struct Strongroom
        {
            public partial int Plating { get; set; }
        }

        // Added to every vault, strongrooms with them
        [ArchetypeMixin(Replication.None, Exported = true)]
        [Extends(typeof(Vault))]
        public readonly partial struct Trapped
        {
            public partial int Damage { get; set; }
        }

        public sealed class VaultMod(ILog log, IEntities entities) : IAbiMod
        {
            private Vault _armoury;

            [CreateHandler] internal void Made(Vault vault) => log.Info($"made {vault.Tag} with {vault.Gold}");
            [CreateHandler] internal void Arm(Trapped trapped) => trapped.Damage = 5;
            [DeleteHandler] internal void Gone(Vault vault) => log.Info($"gone {vault.Tag}, still found: {Vault.TryFindBySerial(vault.Serial, out _)}");

            public void Start()
            {
                _armoury = entities.Create<Vault>();
                _armoury.Serial = 7;
                _armoury.Tag = "armoury";
                _armoury.Gold = 3;
                _armoury.Seal = "wax";

                var deep = entities.Create<Strongroom>();
                deep.Serial = 8;             // a vault's field, shown on what is built on it
                deep.Tag = "deep";
                deep.Plating = 2;

                log.Info($"{Vault.TryFindBySerial(7, out var bySerial)} {bySerial.Tag}; {Vault.TryFindByTag("deep", out var byTag)} {byTag.Serial} {byTag.Is<Strongroom>()}; "
                    + $"{Sealed.TryFindBySeal("wax", out var bySeal)} {bySeal.As<Vault>().Gold}; {Vault.TryFindBySerial(9, out _)} {Vault.TryFindByTag("", out _)}");

                try { deep.Serial = 7; } catch (System.Exception e) { log.Info(e.Message); }
                _armoury.Serial = 9;         // moves it in that index
                log.Info($"{Vault.TryFindBySerial(7, out _)} {Vault.TryFindBySerial(9, out var moved)} {moved.Tag} {deep.Serial}");

                var vaults = 0;
                foreach (var vault in entities.Query<Vault>())
                    vaults++;
                log.Info($"{vaults} vaults, handlers told so far: none");
            }

            public void Update()
            {
                log.Info($"armed for {_armoury.As<Trapped>().Damage}");
                entities.Delete(_armoury);
                log.Info($"{Vault.TryFindBySerial(9, out _)} {Vault.TryFindByTag("armoury", out _)} {Sealed.TryFindBySeal("wax", out _)}");
            }
        }
        """;

    [Fact]
    public void Indexed_fields_lookups_handlers_a_shape_built_on_another_and_a_mixin_added_to_one_from_C_sharp()
    {
        var (folder, _, _, json) = Build("Vaults", Vaults);
        var schema = Read(json);

        Assert.Equal(["serial", "tag"], schema.Shapes.Single(s => s.Name == "Vaults.Vault").Fields.Where(f => f.Indexed).Select(f => f.Name));
        Assert.Equal("Vaults.Vault", schema.Shapes.Single(s => s.Name == "Vaults.Strongroom").Base);
        Assert.Equal(("Vaults.Vault", "Vaults.Trapped"), (schema.Extends.Single().Shape, schema.Extends.Single().Mixin));

        Serve(schema);
        var (instance, code, message) = _host.Create(_cs, "Test.Vaults", folder, entry: null);
        Assert.True(instance != 0, $"{code}: {message}");
        Assert.Equal((RmStatus.Ok, ""), _host.Phase(_cs, instance, RmPhase.Start));
        Assert.Equal((RmStatus.Ok, ""), _host.Phase(_cs, instance, RmPhase.Update));

        Assert.Equal(
            [
                "True armoury; True 8 True; True 3; False False",
                "InvalidOperationException: Another entity holds this value of Vaults.Vault.serial already: an indexed value names one entity.",
                "False True armoury 8",
                "2 vaults, handlers told so far: none",
                // Told when the mod returned to the host: the fields were set by then
                "made armoury with 3",
                "made deep with 0",
                "armed for 5",
                "gone armoury, still found: True",
                "False False False",
            ],
            _host.Log.Lines);
        _host.Destroy(_cs, instance);
    }

    [Fact]
    public void A_C_sharp_mod_reads_a_shape_bridged_from_the_SDK_before_through_types_from_its_file_and_cannot_write_it()
    {
        // What a 1.0 mod ships for SDK 2.0 mods: its shapes under names fixed for good, each saying where it is stored
        const string bridge = """
            { "mixins": [ { "name": "Game.Vitals", "stored": "Some.VitalsComponent",
                            "fields": [ { "name": "hp", "kind": "f32", "stored": "_hp" }, { "name": "is_dead", "kind": "bool", "stored": "_dead" },
                                        { "name": "nickname", "kind": "str64", "stored": "_name" } ] } ],
              "shapes": [ { "name": "Game.Npc", "stored": "", "fields": [], "includes": [ { "mixin": "Game.Vitals", "prefix": "" } ] } ] }
            """;
        var (folder, _, _, carried) = Build("Readers", """
            using ReadyM.Abi.Server;
            using ReadyM.SDK.Server.Entities;

            public sealed class ReaderMod(ILog log, IEntities entities) : IAbiMod
            {
                public void Start()
                {
                    foreach (var npc in entities.Query<Game.Npc>())
                        log.Info($"npc {(int)npc.Hp} dead {npc.IsDead}, as its mixin {(int)npc.As<Game.Vitals>().Hp}");

                    foreach (var npc in entities.Query<Game.Npc>())
                    {
                        // Text lying inline is read where it lies, and has no setter
                        log.Info($"nickname {npc.Nickname}, writable: {typeof(Game.Vitals).GetProperty("Nickname")!.CanWrite}");
                        try { npc.Hp = 1; } catch (System.NotSupportedException e) { log.Info(e.Message); }
                    }
                }

                public void Update() { }
            }
            """, listed: [("/mods/Game/server/v1-schema.json", bridge)]);

        Assert.Null(carried);   // what it read is another mod's: this assembly declares nothing
        var schema = Read(bridge);
        var types = Serve(schema);
        // The server's rows for it: here laid out by the rule, on a relay wherever its own component has them
        var shape = _host.Ecs.ShapeId("Game.Vitals");
        _host.Ecs.Create(shape);
        var row = (byte*)_host.Ecs.ColumnOf("Game.Vitals", "Game.Vitals");
        *(float*)(row + _host.Ecs.FieldOffset("Game.Vitals", "hp")) = 42f;
        row[_host.Ecs.FieldOffset("Game.Vitals", "is_dead")] = 1;
        Unsafe.As<byte, ReadyM.Abi.InlineString64>(ref row[_host.Ecs.FieldOffset("Game.Vitals", "nickname")]) = "Brenna";

        var (instance, code, message) = _host.Create(_cs, "Test.Readers", folder, entry: null);
        Assert.True(instance != 0, $"{code}: {message}");
        Assert.Equal((RmStatus.Ok, ""), _host.Phase(_cs, instance, RmPhase.Start));

        Assert.Equal(
            [
                "npc 42 dead True, as its mixin 42",
                "nickname Brenna, writable: False",
                // This server gave the field no write recipe, so it stays read only
                "This field is held in a component of the SDK before and has no write recipe on this server: SDK 2.0 mods read it and cannot write it yet.",
            ],
            _host.Log.Lines);
        _host.Destroy(_cs, instance);
    }

    [Fact]
    public void A_struct_is_its_bytes_in_a_bridged_component_and_a_shifted_number_reads_as_its_value()
    {
        // As the host's own file bridges a cell: its id a struct of two inline strings and a number kept shifted
        const string bridge = """
            { "core": true,
              "structs": [ { "name": "ReadyM.FullCellId",
                             "fields": [ { "name": "area_id", "kind": "str256" }, { "name": "cell_id", "kind": "str256" }, { "name": "dimension", "kind": "i32", "bias": 2 } ] } ],
              "shapes": [ { "name": "ReadyM.Cell", "stored": "Some.CellScopeComponent",
                            "fields": [ { "name": "full_cell_id", "kind": "ReadyM.FullCellId", "stored": "_fullCellId" }, { "name": "master_client", "kind": "u16", "stored": "_masterClient" },
                                        { "name": "layer", "kind": "i32", "stored": "_layer._stored", "bias": 2 } ] } ] }
            """;
        var (folder, _, _, _) = Build("Cells", """
            using ReadyM.Abi.Server;
            using ReadyM.SDK.Server.Entities;

            public sealed class CellMod(ILog log, IEntities entities) : IAbiMod
            {
                public void Start()
                {
                    foreach (var cell in entities.Query<ReadyM.Cell>())
                    {
                        ReadyM.FullCellId id = cell.FullCellId;   // a copy: the same bytes as the field
                        log.Info($"{System.Runtime.CompilerServices.Unsafe.SizeOf<ReadyM.FullCellId>()} bytes");
                        var mine = id;
                        mine.Dimension = 7;   // the copy is the mod's own
                        mine.CellId = "Bravil";
                        log.Info($"mine: {mine.CellId} {mine.Dimension}, the row: {cell.FullCellId.CellId} {cell.FullCellId.Dimension}");
                        log.Info($"{id.CellId} in {id.AreaId}, dimension {id.Dimension}, layer {cell.Layer}, simulated by {cell.MasterClient}");

                        // Kept past the loop, read from the row the host locates
                        var kept = cell.Keep();
                        log.Info($"kept: {kept.FullCellId.CellId}, {kept.FullCellId.Dimension}");
                        log.Info($"written: {typeof(ReadyM.Cell).GetProperty("Layer")!.CanWrite} {typeof(ReadyM.Cell).GetProperty("FullCellId")!.CanWrite}");
                    }
                }

                public void Update() { }
            }
            """, listed: [("/relay/v1-schema.json", bridge)]);

        Serve(Read(bridge));
        _host.Ecs.Create(_host.Ecs.ShapeId("ReadyM.Cell"));
        var row = (byte*)_host.Ecs.ColumnOf("ReadyM.Cell", "ReadyM.Cell");
        Assert.Equal((0, 256, 512), (_host.Ecs.FieldOffset("ReadyM.Cell", "full_cell_id.area_id"), _host.Ecs.FieldOffset("ReadyM.Cell", "full_cell_id.cell_id"), _host.Ecs.FieldOffset("ReadyM.Cell", "full_cell_id.dimension")));
        Unsafe.As<byte, ReadyM.Abi.InlineString256>(ref row[0]) = "Tamriel";
        Unsafe.As<byte, ReadyM.Abi.InlineString256>(ref row[256]) = "Anvil";
        *(int*)(row + _host.Ecs.FieldOffset("ReadyM.Cell", "full_cell_id.dimension")) = 2;   // dimension 0, kept shifted
        *(int*)(row + _host.Ecs.FieldOffset("ReadyM.Cell", "layer")) = 7;
        *(ushort*)(row + _host.Ecs.FieldOffset("ReadyM.Cell", "master_client")) = 513;

        var (instance, code, message) = _host.Create(_cs, "Test.Cells", folder, entry: null);
        Assert.True(instance != 0, $"{code}: {message}");
        Assert.Equal((RmStatus.Ok, ""), _host.Phase(_cs, instance, RmPhase.Start));

        Assert.Equal(["516 bytes", "mine: Bravil 7, the row: Anvil 0", "Anvil in Tamriel, dimension 0, layer 5, simulated by 513", "kept: Anvil, 0", "written: False False"], _host.Log.Lines);
        _host.Destroy(_cs, instance);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LockRow
    {
        public byte Dirty, Api;
        public int Level;
        public byte IsLocked;
    }

    [Fact]
    public void A_bridged_field_with_a_write_recipe_is_written_in_place_from_a_row_and_through_the_host_from_a_handle()
    {
        const string bridge = """
            { "mixins": [ { "name": "Game.Lock", "stored": "Some.LockComponent",
                            "fields": [ { "name": "masks", "kind": "u16", "stored": "_masks" }, { "name": "level", "kind": "i32", "stored": "_level" },
                                        { "name": "is_locked", "kind": "bool", "stored": "_isLocked" } ] },
                          { "name": "Game.LockTimes", "stored": "Some.LockComponent+ChangeComponent",
                            "fields": [ { "name": "level_at", "kind": "u32", "stored": "LevelLastChanged" }, { "name": "is_locked_at", "kind": "u32", "stored": "IsLockedLastChanged" } ] } ],
              "shapes": [ { "name": "Game.Door", "stored": "", "fields": [],
                            "includes": [ { "mixin": "Game.Lock", "prefix": "" }, { "mixin": "Game.LockTimes", "prefix": "" } ] } ] }
            """;
        var (folder, _, _, _) = Build("Writers", """
            using ReadyM.Abi.Server;
            using ReadyM.SDK.Server.Entities;

            public sealed class WriterMod(ILog log, IEntities entities) : IAbiMod
            {
                private Game.Door _kept;

                public void Start()
                {
                    foreach (var door in entities.Query<Game.Door>())
                    {
                        door.Level = 40;            // in place: the value, both bits, the time
                        _kept = door.Keep();
                    }
                }

                public void Update()
                {
                    _kept.IsLocked = true;          // by its handle: through the host, by the same recipe
                    log.Info($"{_kept.Level} {_kept.IsLocked}");
                }
            }
            """, listed: [("/mods/Game/server/v1-schema.json", bridge)]);

        Serve(Read(bridge));
        // As the relay: the lock's times are in the component after it, and its fields have recipes
        _host.Ecs.TimesOf("Game.Lock", "Game.LockTimes");
        var times = _host.Ecs.ComponentId("Game.LockTimes");
        _host.Ecs.AllowWrite("Game.Lock", "level", new RmWriteRecipe { ValueOffset = 4, ValueSize = 4, MaskSize = 1, Bit = 0, DirtyOffset = 0, ApiOffset = 1, TimeComponent = times, TimeOffset = 0 });
        _host.Ecs.AllowWrite("Game.Lock", "is_locked", new RmWriteRecipe { ValueOffset = 8, ValueSize = 1, MaskSize = 1, Bit = 1, DirtyOffset = 0, ApiOffset = 1, TimeComponent = times, TimeOffset = 4 });
        _host.Ecs.Create(_host.Ecs.ShapeId("Game.Lock"));
        var row = (LockRow*)_host.Ecs.ColumnOf("Game.Lock", "Game.Lock");
        var stamped = (uint*)_host.Ecs.ColumnOf("Game.Lock", "Game.LockTimes");
        _host.Ecs.Clock = 500;

        var (instance, code, message) = _host.Create(_cs, "Test.Writers", folder, entry: null);
        Assert.True(instance != 0, $"{code}: {message}");
        Assert.Equal((RmStatus.Ok, ""), _host.Phase(_cs, instance, RmPhase.Start));

        Assert.Equal((40, (byte)1, (byte)1, 500u, 0u), (row->Level, row->Dirty, row->Api, stamped[0], stamped[1]));
        Assert.Equal(0, _host.Ecs.HostWrites);          // in place: the host was not called

        _host.Ecs.Clock = 501;
        Assert.Equal((RmStatus.Ok, ""), _host.Phase(_cs, instance, RmPhase.Update));

        Assert.Equal(((byte)1, (byte)3, (byte)3, 501u), (row->IsLocked, row->Dirty, row->Api, stamped[1]));
        Assert.Equal(1, _host.Ecs.HostWrites);
        Assert.Equal(["40 True"], _host.Log.Lines);
        _host.Destroy(_cs, instance);
    }
}
