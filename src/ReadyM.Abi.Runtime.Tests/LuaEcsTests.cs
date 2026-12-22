using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using ReadyM.Abi;
using ReadyM.Abi.LuaContracts;

namespace ReadyM.Abi.Runtime.Tests;

// A Lua mod reading the ECS: the cursor and its fields of every kind, a struct field as a view of the row that compares
// whole and copies, fields as loop variables, an entity kept past its loop, and every view refusing once its query has
// ended. Skipped when readym_lua is not built.
[Collection(nameof(FakeHost))]
public sealed unsafe class LuaEcsTests : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Place
    {
        public int X;
        public long Y;
        public fixed byte Name[256];   // an inline string: length, wide flag, bytes
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Thing
    {
        public byte Flag;
        public sbyte Small;
        public ushort Master;
        public short Level;
        public uint Count;
        public float Speed;
        public double Mass;
        public ulong Big;
        public Place Place;
    }

    private readonly FakeHost _host = new();
    private readonly string _root = Path.Combine(Path.GetTempPath(), "abi-lua-ecs-tests", Guid.NewGuid().ToString("N"));
    private Thing* _things;

    public LuaEcsTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        _host.Dispose();
        Directory.Delete(_root, true);
    }

    private static RmRuntimeApi* Runtime()
    {
        if (!NativeLibrary.TryLoad("readym_lua", typeof(LuaEcsTests).Assembly, null, out var library))
            Assert.Skip("readym_lua is not built");
        var get = (delegate* unmanaged<RmRuntimeApi**, int>)NativeLibrary.GetExport(library, "rm_get_runtime_api");
        RmRuntimeApi* api;
        Assert.Equal(RmStatus.Ok, get(&api));
        return api;
    }

    private static Thing Make(ushort master, int x, string name, bool wide)
    {
        var thing = new Thing { Flag = 1, Small = -3, Master = master, Level = -200, Count = 4_000_000_000, Speed = 1.5f, Mass = 2.25, Big = 7, Place = { X = x, Y = -5_000_000_000 } };
        var bytes = (wide ? Encoding.Unicode : Encoding.UTF8).GetBytes(name);
        thing.Place.Name[0] = (byte)bytes.Length;
        thing.Place.Name[1] = (byte)(wide ? 1 : 0);
        for (var i = 0; i < bytes.Length; i++)
            thing.Place.Name[2 + i] = bytes[i];
        return thing;
    }

    private static int Offset<T, TField>(ref T of, ref TField field) => (int)Unsafe.ByteOffset(ref Unsafe.As<T, byte>(ref of), ref Unsafe.As<TField, byte>(ref field));

    // The schema a relay would hand the part: the SDK's, and one shape over the test component, laid out as it really is
    private string Schema()
    {
        _things = _host.Ecs.Add("Test.Thing", Make(3, 10, "Anvil", wide: true), Make(4, 20, "Brüma", wide: false), Make(3, 10, "Anvil", wide: true));
        var id = _host.Ecs.ComponentId("Test.Thing");
        Thing t = default;
        var shapes = $$"""
            return { __shapes = {
              structs = { ["Test.Place"] = { size = {{sizeof(Place)}}, fields = {
                x = { {{Offset(ref t.Place, ref t.Place.X)}}, "i32" }, y = { {{Offset(ref t.Place, ref t.Place.Y)}}, "i64" },
                name = { {{Offset(ref t.Place, ref t.Place.Name[0])}}, "str256" } } } },
              shapes = { Thing = { components = { {{id}} }, fields = {
                flag = { 1, {{Offset(ref t, ref t.Flag)}}, "bool" }, small = { 1, {{Offset(ref t, ref t.Small)}}, "i8" },
                master = { 1, {{Offset(ref t, ref t.Master)}}, "u16" }, level = { 1, {{Offset(ref t, ref t.Level)}}, "i16" },
                count = { 1, {{Offset(ref t, ref t.Count)}}, "u32" }, speed = { 1, {{Offset(ref t, ref t.Speed)}}, "f32" },
                mass = { 1, {{Offset(ref t, ref t.Mass)}}, "f64" }, big = { 1, {{Offset(ref t, ref t.Big)}}, "u64" },
                place = { 1, {{Offset(ref t, ref t.Place)}}, "Test.Place" } } } } } }
            """;
        return SdkSchemaComposer.Compose([global::ReadyM.Abi.Server.SdkSchema.Lua, shapes]);
    }

    private nint Mod(RmRuntimeApi* runtime, string name, string lua)
    {
        var path = Path.Combine(_root, name, "main.lua");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, lua.Replace("\r\n", "\n"));
        var (instance, code, message) = _host.Create(runtime, "Test." + name, Path.GetDirectoryName(path)!, path, Schema());
        Assert.True(instance != 0, $"{code}: {message}");
        return instance;
    }

    [Fact]
    public void The_cursor_reads_fields_of_every_kind_and_a_struct_field_through_one_view_with_one_host_call()
    {
        var runtime = Runtime();
        var instance = Mod(runtime, "Cursor", """
            local Thing, entities = readym.shapes.Thing, readym.entities
            local mod = {}
            function mod.start()
                local views = {}
                for thing in entities.query(Thing) do
                    print(thing.flag, thing.small, thing.master, thing.level, thing.count, thing.speed, thing.mass, thing.big)
                    print(thing.place.x, thing.place.y, thing.place.name)
                    views[thing.place] = true
                end
                local n = 0
                for _ in pairs(views) do n = n + 1 end
                print("views", n, readym.ecs, readym.__internal, readym.__shapes)
            end
            return mod
            """);

        Assert.Equal((RmStatus.Ok, ""), _host.Phase(runtime, instance, RmPhase.Start));

        Assert.Equal(
            [
                "true -3 3 -200 4000000000 1.5 2.25 7", "10 -5000000000 Anvil",
                "true -3 4 -200 4000000000 1.5 2.25 7", "20 -5000000000 Brüma",
                "true -3 3 -200 4000000000 1.5 2.25 7", "10 -5000000000 Anvil",
                "views 1 nil nil nil",   // one sub-view object for the whole loop, and nothing internal in readym
            ],
            _host.Log.Lines);
        Assert.Equal(1, _host.Ecs.Queries);
        _host.Destroy(runtime, instance);
    }

    [Fact]
    public void A_struct_compares_whole_copies_to_a_value_of_its_own_and_select_yields_fields_by_path()
    {
        var runtime = Runtime();
        var instance = Mod(runtime, "Structs", """
            local Thing, entities = readym.shapes.Thing, readym.entities
            local mod = {}
            function mod.start()
                local first
                for thing in entities.query(Thing) do
                    first = first or thing.place:copy()
                    print(thing.place == first, thing.place == thing.place, first == first:copy(), thing.place == 5)
                end
                print(first.x, first.name)

                for thing, master, name, place in entities.query(Thing):select(Thing.master, Thing.place.name, Thing.place) do
                    print(master, name, place.x, place == first, thing.level)
                end
            end
            return mod
            """);

        Assert.Equal((RmStatus.Ok, ""), _host.Phase(runtime, instance, RmPhase.Start));

        Assert.Equal(
            [
                "true true true false", "false true true false", "true true true false",
                "10 Anvil",
                "3 Anvil 10 true -200", "4 Brüma 20 false -200", "3 Anvil 10 true -200",
            ],
            _host.Log.Lines);
        Assert.Equal(2, _host.Ecs.Queries);
        _host.Destroy(runtime, instance);
    }

    [Fact]
    public void A_kept_entity_reads_through_the_host_until_it_is_gone_and_sees_what_changed()
    {
        var runtime = Runtime();
        var instance = Mod(runtime, "Kept", """
            local Thing, entities = readym.shapes.Thing, readym.entities
            local mod, kept = {}, nil
            function mod.start()
                for thing in entities.query(Thing) do
                    if thing.master == 4 then kept = thing:keep() end
                end
                print(kept:is_alive(), kept.master, kept.place.name, kept == kept)
            end
            function mod.update()
                print(kept:is_alive(), pcall(function() return kept.master end))
            end
            return mod
            """);

        _host.Phase(runtime, instance, RmPhase.Start);
        _things[1].Master = 9;
        _host.Phase(runtime, instance, RmPhase.Update);
        _host.Ecs.Kill(_host.Ecs.EntityAt(0, 1));
        _host.Phase(runtime, instance, RmPhase.Update);

        Assert.Equal(["true 4 Brüma true", "true true 9", "false false the entity is gone"], _host.Log.Lines.Select(l => l.Replace("Test.Kept/main.lua:10: ", "")));
        _host.Destroy(runtime, instance);
    }

    [Fact]
    public void Every_view_refuses_once_its_query_has_ended_at_the_loops_end_or_when_the_mods_call_returns()
    {
        var runtime = Runtime();
        var instance = Mod(runtime, "Ended", """
            local Thing, entities = readym.shapes.Thing, readym.entities
            local mod, cursor, place = {}, nil, nil
            function mod.start()
                local q = entities.query(Thing)
                for thing in q do cursor, place = thing, thing.place end
                print(pcall(function() return cursor.master end))
                print(pcall(function() return place.x end))

                -- left by break: still readable in this call, ended once it returns
                for thing in entities.query(Thing) do cursor, place = thing, thing.place break end
                print(cursor.master, place.x)
                print(pcall(function() return cursor.nope end))
            end
            function mod.update()
                print(pcall(function() return cursor.master end))
                print(pcall(function() return place.x end))
                local again = 0
                for _ in entities.query(Thing) do again = again + 1 end
                print(again)
            end
            return mod
            """);

        _host.Phase(runtime, instance, RmPhase.Start);
        _host.Phase(runtime, instance, RmPhase.Update);

        const string ended = "the query this view belongs to has ended: keep() an entity or copy() a struct to use it after the loop";
        Assert.Equal(
            [
                $"false {ended}", $"false {ended}",
                "3 10", "false this shape has no field 'nope'",
                $"false {ended}", $"false {ended}", "3",
            ],
            _host.Log.Lines.Select(l => System.Text.RegularExpressions.Regex.Replace(l, @"Test\.Ended/main\.lua:\d+: ", "")));
        _host.Destroy(runtime, instance);
    }

    [Fact]
    public void A_shape_over_a_mods_own_component_is_matched_and_counted_and_its_fields_refuse()
    {
        var runtime = Runtime();
        var instance = Mod(runtime, "ModOwned", """
            local Thing, entities = readym.shapes.Thing, readym.entities
            local mod = {}
            function mod.start()
                local n, kept = 0, nil
                for thing in entities.query(Thing) do
                    n = n + 1
                    kept = kept or thing:keep()
                    if n == 1 then print(pcall(function() return thing.master end)) end
                end
                print(n, kept:is_alive())
            end
            return mod
            """);
        _host.Ecs.ModOwned = true;

        Assert.Equal((RmStatus.Ok, ""), _host.Phase(runtime, instance, RmPhase.Start));

        Assert.Equal(["false Test.ModOwned/main.lua:8: this field's component is a mod's own, which Lua mods cannot read yet", "3 true"], _host.Log.Lines);
        _host.Destroy(runtime, instance);
    }

    // --- A shape a mod declares: the host stores it, and the rules are the host's -------------------------------------

    [StructLayout(LayoutKind.Sequential)]
    private struct Flag
    {
        public int Team;
        public byte Captured;
        public uint Label;
        public double Weight;
    }

    private const string FlagDeclaration = """local Flag = readym.shape("Test.Flag", { team = "i32", captured = "bool", label = "string", weight = "f64" })""";

    private Flag* _flags;

    // What the relay hands a part whose mod declares Test.Flag: the shape as the server read it, laid out by the one rule
    private nint FlagMod(RmRuntimeApi* runtime, string name, string lua)
    {
        var declared = LuaSchemaParser.Parse(FlagDeclaration, out var errors).Shapes.Single();
        Assert.Empty(errors);
        var stride = ShapeLayout.Of(declared, out var offsets);
        Assert.Equal(sizeof(Flag), stride);
        var (shape, data) = _host.Ecs.DeclareShape(declared.Name, stride);
        _flags = (Flag*)data;
        var fields = string.Join(", ", declared.Fields.Select((f, i) => $"{f.Name} = {{ 1, {offsets[i]}, \"{ShapeLayout.NameOf(f.Kind)}\" }}"));
        var schema = SdkSchemaComposer.Compose([
            global::ReadyM.Abi.Server.SdkSchema.Lua,
            $"return {{ __shapes = {{ structs = {{}}, shapes = {{ [\"{declared.Name}\"] = {{ shape = {shape}, components = {{ {shape} }}, fields = {{ {fields} }} }} }} }} }}",
        ]);

        var path = Path.Combine(_root, name, "main.lua");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, (FlagDeclaration + "\nlocal entities = readym.entities\n" + lua).Replace("\r\n", "\n"));
        var (instance, code, message) = _host.Create(runtime, "Test." + name, Path.GetDirectoryName(path)!, path, schema);
        Assert.True(instance != 0, $"{code}: {message}");
        return instance;
    }

    [Fact]
    public void A_mod_creates_entities_of_a_shape_it_declares_and_reads_and_writes_their_fields_in_the_hosts_memory()
    {
        var runtime = Runtime();
        var instance = FlagMod(runtime, "Flags", """
            local mod = {}
            function mod.start()
                local red = entities.create(Flag, { team = 1, label = "Red base", weight = 2.5 })
                entities.create(Flag, { team = 2, label = "Blue base" })
                entities.create(Flag)
                print(red.team, red.captured, red.label, red.weight)
                red.captured = true
                red.label = "Red keep"
                for flag in entities.query(Flag) do
                    print(flag.team, flag.captured, flag.label, flag.weight)
                    flag.weight = flag.team * 10
                end
                for _, weight, label in entities.query(Flag):select(Flag.weight, Flag.label) do print(weight, label) end
            end
            return mod
            """);

        Assert.Equal((RmStatus.Ok, ""), _host.Phase(runtime, instance, RmPhase.Start));

        Assert.Equal(
            [
                "1 false Red base 2.5",
                "1 true Red keep 2.5", "2 false Blue base 0.0", "0 false  0.0",
                "10.0 Red keep", "20.0 Blue base", "0.0 ",
            ],
            _host.Log.Lines);

        // The same bytes, read as the struct the layout rule describes
        Assert.Equal(3, _host.Ecs.CountOf("Test.Flag"));
        Assert.Equal((1, (byte)1, "Red keep", 10.0), (_flags[0].Team, _flags[0].Captured, _host.Ecs.TextOf((int)_flags[0].Label), _flags[0].Weight));
        Assert.Equal((2, (byte)0, "Blue base", 20.0), (_flags[1].Team, _flags[1].Captured, _host.Ecs.TextOf((int)_flags[1].Label), _flags[1].Weight));
        Assert.Equal(0u, _flags[2].Label);   // the empty text
        Assert.Equal(_host.Ecs.Intern("Red keep"), (int)_flags[0].Label);
        Assert.Equal(0, _host.Ecs.OpenQueries);
        _host.Destroy(runtime, instance);
    }

    [Fact]
    public void A_delete_in_a_loop_waits_for_the_loops_end_a_create_in_a_loop_is_refused_and_both_rules_are_the_hosts()
    {
        var runtime = Runtime();
        var instance = FlagMod(runtime, "Rules", """
            local mod = {}
            function mod.start()
                for team = 1, 3 do entities.create(Flag, { team = team }) end
            end
            function mod.update()
                local walked = 0
                for flag in entities.query(Flag) do
                    walked = walked + 1
                    if flag.team == 1 then
                        print(entities.delete(flag), entities.delete(flag), flag.team)   -- asked, asked already, still readable
                        print(pcall(entities.create, Flag))
                    end
                end
                local left = 0
                for _ in entities.query(Flag) do left = left + 1 end
                print(walked, left)
            end
            return mod
            """);

        _host.Phase(runtime, instance, RmPhase.Start);
        _host.Ecs.Calls.Clear();
        Assert.Equal((RmStatus.Ok, ""), _host.Phase(runtime, instance, RmPhase.Update));

        Assert.Equal(
            ["true false 1", "false entities.create: InvalidOperationException: An entity cannot be created while a query is open: create it after the loop.", "3 2"],
            _host.Log.Lines);
        Assert.Equal(["delete deferred", "delete applied"], _host.Ecs.Calls);
        Assert.Equal(0, _host.Ecs.OpenQueries);
        _host.Destroy(runtime, instance);
    }

    [Fact]
    public void A_value_that_does_not_fit_its_field_is_refused_and_a_create_that_fails_leaves_no_entity_behind()
    {
        var runtime = Runtime();
        var instance = FlagMod(runtime, "Strict", """
            local mod = {}
            local function try(f, ...) local ok, err = pcall(f, ...) print(ok, (tostring(err):gsub("^.-: ", "", 1))) end
            function mod.start()
                local flag = entities.create(Flag, { team = 7 })
                try(function() flag.team = "seven" end)
                try(function() flag.team = 1.5 end)
                try(function() flag.team = 2^40 end)
                try(function() flag.captured = 1 end)
                try(function() flag.label = 5 end)
                try(function() flag.weight = "heavy" end)
                try(function() flag.nope = 1 end)
                try(entities.create, Flag, { team = 1, nope = true })
                try(entities.create, Flag, { team = "x" })
                try(readym.shape, "Test.Unknown", {})
                print(flag.team)
                for _ in entities.query(Flag) do break end   -- left open here, closed when this call returns
            end
            return mod
            """);

        Assert.Equal((RmStatus.Ok, ""), _host.Phase(runtime, instance, RmPhase.Start));

        Assert.Equal(
            [
                "false team is an integer, got string",
                "false team is an integer, got a number with a fraction",
                "false team cannot hold 1099511627776: out of range",
                "false captured is a boolean, got number",
                "false label is a string, got number",
                "false weight is a number, got string",
                "false this shape has no field 'nope'",
                "false this shape has no field 'nope'",   // from entities.create: the helper drops the prefix up to the first colon
                "false team is an integer, got string",
                "false the server did not read Test.Unknown from this mod: declare it in the entry file, with its fields written out as a table in the call",
                "7",
            ],
            _host.Log.Lines);
        Assert.Equal(1, _host.Ecs.CountOf("Test.Flag"));   // neither failed create left its entity
        Assert.Equal(0, _host.Ecs.OpenQueries);
        _host.Destroy(runtime, instance);
    }

    // --- Structs and enums a mod declares -----------------------------------------------------------------------------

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

    [StructLayout(LayoutKind.Sequential)]
    private struct Banner
    {
        public int Team;
        public Vector3 Position;
        public Marker Marker;
    }

    private const string BannerDeclarations = """
        local Vector3 = readym.struct("Test.Vector3", { x = "f32", y = "f32", z = "f32" })
        local Marker = readym.struct("Test.Marker", { name = "string", at = "Test.Vector3" })
        local Team = readym.enum("Test.Team", { red = 1, blue = 2 })
        local Banner = readym.shape("Test.Banner", { team = "Test.Team", position = "Test.Vector3", marker = "Test.Marker" })
        local entities = readym.entities
        """;

    private Banner* _banners;

    // What the relay hands a part: every declared struct, enum and shape, laid out by the one rule
    private nint BannerMod(RmRuntimeApi* runtime, string name, string lua)
    {
        var declared = LuaSchemaParser.Parse(BannerDeclarations, out var errors);
        Assert.Empty(errors);
        var types = SchemaTypes.Resolve([declared], out var problems);
        Assert.Empty(problems);

        static string Fields(IReadOnlyList<ShapeField> fields, int[] offsets, SchemaTypes types, string column) =>
            string.Join(", ", fields.Select((f, i) => $"{f.Name} = {{ {column}{offsets[i]}, \"{ShapeLayout.RuntimeKind(f, types)}\" }}"));

        var structs = string.Join(", ", types.Structs.Select(t =>
        {
            var size = ShapeLayout.Of(t.Fields, types, out var offsets, out _);
            return $"[\"{t.Name}\"] = {{ size = {size}, fields = {{ {Fields(t.Fields, offsets, types, "")} }} }}";
        }));
        var enums = string.Join(", ", types.Enums.Select(e => $"[\"{e.Name}\"] = {{ {string.Join(", ", e.Values.Select(v => $"{v.Name} = {v.Value}"))} }}"));
        var banner = declared.Shapes.Single();
        Assert.Equal(sizeof(Banner), ShapeLayout.Of(banner, types, out var bannerOffsets));
        var (shape, data) = _host.Ecs.DeclareShape(banner, types);
        _banners = (Banner*)data;
        var schema = SdkSchemaComposer.Compose([
            global::ReadyM.Abi.Server.SdkSchema.Lua,
            $"return {{ __shapes = {{ structs = {{ {structs} }}, enums = {{ {enums} }}, shapes = {{ [\"{banner.Name}\"] = {{ shape = {shape}, components = {{ {shape} }}, fields = {{ {Fields(banner.Fields, bannerOffsets, types, "1, ")} }} }} }} }} }}",
        ]);

        var path = Path.Combine(_root, name, "main.lua");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, (BannerDeclarations + "\n" + lua).Replace("\r\n", "\n"));
        var (instance, code, message) = _host.Create(runtime, "Test." + name, Path.GetDirectoryName(path)!, path, schema);
        Assert.True(instance != 0, $"{code}: {message}");
        return instance;
    }

    [Fact]
    public void A_struct_field_is_written_whole_or_one_member_at_a_time_and_an_enum_is_its_number()
    {
        var runtime = Runtime();
        var instance = BannerMod(runtime, "Banners", """
            local mod = {}
            function mod.start()
                local kept = entities.create(Banner, { team = Team.blue, position = { x = 1, y = 2, z = 3 }, marker = { name = "gate", at = { z = 9 } } })
                entities.create(Banner, { team = Team.red })
                print(Team.red, Team.blue, Team.green, kept.team == Team.blue)

                for banner in entities.query(Banner) do
                    if banner.team == Team.blue then
                        banner.position.z = 10                    -- one member, in the host's memory
                        banner.marker.at.x = 7                    -- and one two levels in
                        banner.marker.name = "keep"
                        print(banner.position.x, banner.position.z, banner.marker.name, banner.marker.at.x, banner.marker.at.z)
                    else
                        banner.position = kept.position           -- whole, from a copy
                        banner.marker = { name = "second" }       -- whole, from a table: what is left out is zero
                        banner.marker.at = Vector3{ y = 5 }       -- whole, from a value the mod made
                    end
                end

                kept.position = { x = -1 }
                print(kept.position.x, kept.position.y, kept.position == Vector3{ x = -1 }, kept.position == Vector3())

                local own = kept.position:copy()
                own.y = 4
                print(own.x, own.y, kept.position.y)
                local names = {}
                for name, value in pairs(Team) do names[#names + 1] = name .. "=" .. value end
                table.sort(names)
                print(table.concat(names, ","))
                -- By name, as a mod reaches another mod's: no declaration of its own to get them from
                print(readym.enums.Test.Team == Team, readym.structs.Test.Vector3{ y = 2 } == Vector3{ y = 2 }, pcall(function() return readym.enums.Test.Nope end))
            end
            return mod
            """);

        Assert.Equal((RmStatus.Ok, ""), _host.Phase(runtime, instance, RmPhase.Start));

        Assert.Equal(
            [
                "1 2 nil true",
                "1.0 10.0 keep 7.0 9.0",
                "-1.0 0.0 true false",
                "-1.0 4.0 0.0",
                "blue=2,red=1",
                "true true false Test.Banners/main.lua:36: readym.enums.Test has no 'Nope'",
            ],
            _host.Log.Lines);

        Assert.Equal((2, -1f, 0f, 0f), (_banners[0].Team, _banners[0].Position.X, _banners[0].Position.Y, _banners[0].Position.Z));
        Assert.Equal(("keep", 7f, 0f, 9f), (_host.Ecs.TextOf((int)_banners[0].Marker.Name), _banners[0].Marker.At.X, _banners[0].Marker.At.Y, _banners[0].Marker.At.Z));
        Assert.Equal((1, 1f, 2f, 10f), (_banners[1].Team, _banners[1].Position.X, _banners[1].Position.Y, _banners[1].Position.Z));
        Assert.Equal(("second", 0f, 5f, 0f), (_host.Ecs.TextOf((int)_banners[1].Marker.Name), _banners[1].Marker.At.X, _banners[1].Marker.At.Y, _banners[1].Marker.At.Z));
    }

    [Fact]
    public void A_struct_write_that_cannot_be_made_is_refused_whole_and_a_copy_read_off_an_entity_cannot_be_written()
    {
        var runtime = Runtime();
        var instance = BannerMod(runtime, "Refusals", """
            local mod = {}
            function mod.start()
                local kept = entities.create(Banner, { position = { x = 1, y = 2, z = 3 } })
                print(pcall(function() kept.position = { x = 5, w = 1 } end))
                print(pcall(function() kept.position = { x = 5, y = "high" } end))
                print(pcall(function() kept.position = 5 end))
                print(pcall(function() kept.position = kept.marker end))
                print(pcall(function() kept.position.x = 5 end))
                print(pcall(function() Team.red = 5 end))
                print(pcall(function() Team.green = 5 end))
                print(pcall(entities.create, Banner, { marker = { at = { x = true } } }))
                print(pcall(readym.struct, "Test.Unknown", {}))
                print(pcall(readym.enum, "Test.Unknown", {}))
                print(kept.position.x, kept.position.y, kept.position.z)
            end
            return mod
            """);

        Assert.Equal((RmStatus.Ok, ""), _host.Phase(runtime, instance, RmPhase.Start));

        Assert.Equal(
            [
                "false position: Test.Vector3 has no field 'w'",
                "false y is a number, got string",
                "false position is a Test.Vector3: give a table of its fields or another Test.Vector3, got number",
                "false position is a Test.Vector3, got a Test.Marker",
                "false this Test.Vector3 is a copy, so writing 'x' would change nothing but the copy: assign the whole struct to the entity's field, or :copy() it for one of your own",
                "false an enum's values cannot be changed",
                "false an enum's values cannot be changed",
                "false x is a number, got boolean",
                "false readym.struct: the server did not read Test.Unknown from this mod: declare it in the entry file, with its fields written out as a table in the call",
                "false readym.enum: the server did not read Test.Unknown from this mod: declare it in the entry file, with its values written out as a table in the call",
                "1.0 2.0 3.0",
            ],
            _host.Log.Lines.Select(l => System.Text.RegularExpressions.Regex.Replace(l, @"Test\.Refusals/main\.lua:\d+: ", "")));
        Assert.Equal(1, _host.Ecs.CountOf("Test.Banner"));   // the entity whose initial value did not fit was not left behind
    }

    // --- Mixins, and the core's vectors ---------------------------------------------------------------------------------

    [Fact]
    public void A_shape_shows_its_mixins_fields_as_its_own_and_the_cores_vectors_are_made_by_name()
    {
        const string declarations = """
            local Guarded = readym.mixin("Test.Guarded", { guards = "i32" })
            local Tower = readym.shape("Test.Tower", { "Test.Guarded", height = "f64", at = "ReadyM.Vector3" })
            local Gate = readym.shape("Test.Gate", { "Test.Guarded", open = "bool" })
            local entities = readym.entities
            """;
        var declared = LuaSchemaParser.Parse(declarations, out var errors);
        Assert.Empty(errors);
        var types = SchemaTypes.Resolve([declared], out var problems);
        Assert.Empty(problems);

        // The fake host holds one component per archetype, so each shape is described as the relay would describe one
        // whose fields all sit in one component: what is under test is the Lua side, which only follows the description
        string Describe(ShapeSchema shape)
        {
            var all = ShapeLayout.ComponentsOf(shape, types).SelectMany(c => c.Fields.Select((f, i) => new ShapeField(c.ShownAs[i], f.Kind, f.Type))).ToList();
            var (id, _) = _host.Ecs.DeclareShape(shape.Name, ShapeLayout.Of(all, types, out var offsets, out _));
            return $"[\"{shape.Name}\"] = {{ shape = {id}, components = {{ {id} }}, fields = {{ {string.Join(", ", all.Select((f, i) => $"{f.Name} = {{ 1, {offsets[i]}, \"{ShapeLayout.RuntimeKind(f, types)}\" }}"))} }} }}";
        }

        var structs = string.Join(", ", types.Structs.Select(t =>
        {
            var size = ShapeLayout.Of(t.Fields, types, out var offsets, out _);
            return $"[\"{t.Name}\"] = {{ size = {size}, fields = {{ {string.Join(", ", t.Fields.Select((f, i) => $"{f.Name} = {{ {offsets[i]}, \"{ShapeLayout.RuntimeKind(f, types)}\" }}"))} }} }}";
        }));
        var mixin = $"[\"Test.Guarded\"] = {{ components = {{ 99 }}, fields = {{ guards = {{ 1, 0, \"i32\" }} }} }}";
        var schema = SdkSchemaComposer.Compose([
            global::ReadyM.Abi.Server.SdkSchema.Lua,
            $"return {{ __shapes = {{ structs = {{ {structs} }}, enums = {{}}, shapes = {{ {Describe(declared.Shapes[0])}, {Describe(declared.Shapes[1])}, {mixin} }} }} }}",
        ]);

        var runtime = Runtime();
        var path = Path.Combine(_root, "Mixins", "main.lua");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, (declarations + "\n" + """
            local mod = {}
            function mod.start()
                local tower = entities.create(Tower, { guards = 3, height = 20, at = readym.vector3(1, 2, 3) })
                entities.create(Gate, { guards = 1, open = true })
                tower.guards = tower.guards + 1
                tower.at = readym.vector3(tower.at.x, 9)          -- members left out are zero
                print(tower.guards, tower.height, tower.at.x, tower.at.y, tower.at.z, tower.at == readym.vector3(1, 9, 0))
                print(readym.vector2(1, 2).y, readym.quaternion(0, 0, 0, 1).w, pcall(readym.vector3, "a"))
                print(Guarded == readym.shapes.Test.Guarded, pcall(entities.create, Guarded))
                print(pcall(readym.mixin, "Test.Unknown", {}))
            end
            return mod
            """).Replace("\r\n", "\n"));
        var (instance, code, message) = _host.Create(runtime, "Test.Mixins", Path.GetDirectoryName(path)!, path, schema);
        Assert.True(instance != 0, $"{code}: {message}");

        Assert.Equal((RmStatus.Ok, ""), _host.Phase(runtime, instance, RmPhase.Start));

        Assert.Equal(
            [
                "4 20.0 1.0 9.0 0.0 true",
                "2.0 1.0 false x is a number, got string",
                "true false entities.create: a mod cannot create entities of this shape",
                "false readym.mixin: the server did not read Test.Unknown from this mod: declare it in the entry file, with its fields written out as a table in the call",
            ],
            _host.Log.Lines);
    }

    // --- Indexes, fields as values, handlers, and the entity as its mixin -----------------------------------------------

    private nint Declared(RmRuntimeApi* runtime, string name, string declarations, string lua)
    {
        var declared = LuaSchemaParser.Parse(declarations, out var errors);
        Assert.Empty(errors);
        var types = SchemaTypes.Resolve([declared], out var problems);
        Assert.Empty(problems);

        // As the relay describes them: a shape's fields across its components, a mixin as a shape to query by, and
        // true after a field that is indexed
        var ids = new Dictionary<string, int>();
        foreach (var shape in declared.Shapes)
        {
            var (id, _) = _host.Ecs.DeclareShape(shape, types);
            ids[shape.Name] = id;
        }

        string Fields(IReadOnlyList<ShapeField> fields, List<string> shown, int column)
        {
            ShapeLayout.Of(fields, types, out var offsets, out _);
            return string.Join(", ", fields.Select((f, i) => $"{shown[i]} = {{ {column}, {offsets[i]}, \"{ShapeLayout.RuntimeKind(f, types)}\"{(f.Indexed ? ", true" : "")} }}"));
        }

        var shapes = declared.Shapes.Select(shape =>
        {
            var held = ShapeLayout.ComponentsOf(shape, types);
            return $"[\"{shape.Name}\"] = {{ shape = {ids[shape.Name]}, components = {{ {string.Join(", ", held.Select(c => _host.Ecs.ComponentId(c.Component)))} }}, "
                + $"fields = {{ {string.Join(", ", held.Select((c, column) => Fields(c.Fields, c.ShownAs, column + 1)).Where(text => text.Length > 0))} }} }}";
        }).Concat(declared.Mixins.Select(mixin =>
            $"[\"{mixin.Name}\"] = {{ components = {{ {_host.Ecs.ComponentId(mixin.Name)} }}, fields = {{ {Fields(mixin.Fields, [.. mixin.Fields.Select(f => f.Name)], 1)} }} }}"));
        var schema = SdkSchemaComposer.Compose([
            global::ReadyM.Abi.Server.SdkSchema.Lua,
            $"return {{ __shapes = {{ structs = {{}}, enums = {{}}, shapes = {{ {string.Join(", ", shapes)} }} }} }}",
        ]);

        var path = Path.Combine(_root, name, "main.lua");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, (declarations + "\nlocal entities = readym.entities\n" + lua).Replace("\r\n", "\n"));
        var (instance, code, message) = _host.Create(runtime, "Test." + name, Path.GetDirectoryName(path)!, path, schema);
        Assert.True(instance != 0, $"{code}: {message}");
        return instance;
    }

    private const string Towers = """
        local Guarded = readym.mixin("Test.Guarded", { post = "string", guards = "i32" }, { index = "post" })
        local Tower = readym.shape("Test.Tower", { "Test.Guarded", number = "i32", name = "string", height = "f64" }, { index = { "number", "name" } })
        """;

    [Fact]
    public void An_entity_is_found_by_any_indexed_field_named_through_its_shape_and_an_indexed_write_goes_through_the_host()
    {
        var runtime = Runtime();
        var instance = Declared(runtime, "Found", Towers, """
            local mod = {}
            function mod.start()
                local north = entities.create(Tower, { number = 1, name = "North", post = "gate", height = 30 })
                entities.create(Tower, { number = 2, name = "South" })

                print(entities.find(Tower.number, 2).name, entities.find(Tower.name, "North").number, entities.find(Tower.post, "gate").height)
                print(entities.find(Tower.number, 9), entities.find(Tower.name, ""))

                north.number = 5                                    -- moves it in that index
                for tower in entities.query(Tower) do
                    if tower.number == 2 then tower.name = "Southern" end
                end
                print(entities.find(Tower.number, 1), entities.find(Tower.number, 5).name, entities.find(Tower.name, "Southern").number, entities.find(Tower.name, "South"))

                print(pcall(function() north.number = 2 end))       -- another tower's number
                print(pcall(entities.create, Tower, { number = 5 }))
                print(north.number)

                print(pcall(function() return Tower.hieght end))
                print(pcall(entities.find, Tower.height, 30))
                print(pcall(entities.find, Tower.name, 7))
                print(pcall(entities.find, "name", "North"))
                print(pcall(function() return entities.query(Tower):select("name") end))
                print(pcall(function() return entities.query(Tower):select(Guarded.post) end))
                print(pcall(readym.extend, "Test.Tower", "Test.Guarded"), pcall(readym.extend, "Test.Tower", "Test.Nope"))
            end
            return mod
            """);

        Assert.Equal((RmStatus.Ok, ""), _host.Phase(runtime, instance, RmPhase.Start));

        Assert.Equal(
            [
                "South 1 30.0",
                "nil nil",
                "nil North 2 nil",
                "false number could not be written: InvalidOperationException: Another entity holds this value of Test.Tower.number already: an indexed value names one entity.",
                "false number could not be written: InvalidOperationException: Another entity holds this value of Test.Tower.number already: an indexed value names one entity.",
                "5",
                "false this shape has no field 'hieght'",
                "false entities.find: that field is not indexed: its shape's options name the fields that are",
                "false the value is a string, got number",
                "false entities.find takes a field and a value: write the field as a member of its shape, such as Flag.label",
                "false select takes fields, not string: write the field as a member of its shape, such as Flag.label",
                "false select: a field of another shape than the one queried",
                "true false readym.extend: the server knows no mixin Test.Nope",
            ],
            _host.Log.Lines.Select(l => System.Text.RegularExpressions.Regex.Replace(l, @"Test\.Found/main\.lua:\d+: ", "")));
        Assert.Equal(2, _host.Ecs.CountOf("Test.Tower"));   // the tower whose number was taken did not stay behind
    }

    [Fact]
    public void Handlers_are_told_of_creates_when_the_mod_returns_and_of_deletes_at_once_and_an_entity_reads_as_its_mixin()
    {
        var runtime = Runtime();
        var instance = Declared(runtime, "Told", Towers, """
            local mod, seen = {}, {}
            function mod.start()
                local created = entities.on_created(Tower, function(tower) seen[#seen + 1] = "created " .. tower.name end)
                entities.on_created(Guarded, function(guarded) seen[#seen + 1] = "guarded by " .. guarded.guards end)
                entities.on_deleted(Tower, function(tower) seen[#seen + 1] = "deleted " .. tower.name end)

                local north = entities.create(Tower)
                north.name = "North"                 -- set after the create: the handler still sees it
                north.guards = 3
                print("before returning:", #seen)

                local guarded = north:as(Guarded)    -- the same entity, read as the mixin it holds
                guarded.guards = 4
                print(north.guards, north:as(Tower) ~= nil, entities.scope_of(north, Tower))
                mod.north, mod.created = north, created
            end
            function mod.update()
                print(table.concat(seen, "; "))
                seen = {}
                if mod.done then return end
                mod.done = true
                entities.off(mod.created)
                entities.create(Tower, { name = "South" })
                entities.delete(mod.north)
                print(table.concat(seen, "; "), pcall(entities.off, mod.created))
            end
            return mod
            """);

        Assert.Equal((RmStatus.Ok, ""), _host.Phase(runtime, instance, RmPhase.Start));
        Assert.Equal((RmStatus.Ok, ""), _host.Phase(runtime, instance, RmPhase.Update));
        Assert.Equal((RmStatus.Ok, ""), _host.Phase(runtime, instance, RmPhase.Update));

        Assert.Equal(
            [
                "before returning: 0",
                "4 true nil",
                "created North; guarded by 4",
                "deleted North false entities.off: ArgumentException: No subscription 1: it was ended already, or never made",
                "deleted North; guarded by 0",   // then the second tower: its create handler was ended, the mixin's was not
            ],
            _host.Log.Lines.Take(5).Select(l => System.Text.RegularExpressions.Regex.Replace(l, @"Test\.Told/main\.lua:\d+: ", "")));
    }

    // --- A shape bridged from the SDK before ----------------------------------------------------------------------------

    [Fact]
    public void A_field_the_host_marks_read_only_is_read_and_its_write_refused()
    {
        // As the relay describes a shape held in a 1.0 component: no id to create with, and true in a field's fifth place
        var (id, data) = _host.Ecs.DeclareShape("Game.Npc", 8);
        var schema = SdkSchemaComposer.Compose([
            global::ReadyM.Abi.Server.SdkSchema.Lua,
            $"return {{ __shapes = {{ structs = {{}}, enums = {{}}, shapes = {{ [\"Game.Npc\"] = {{ components = {{ {id} }}, fields = {{ hp = {{ 1, 0, \"f32\", false, true }}, level = {{ 1, 4, \"i32\" }} }} }} }} }} }}",
        ]);
        _host.Ecs.Create(id);
        *(float*)data = 12.5f;

        var runtime = Runtime();
        var path = Path.Combine(_root, "Bridged", "main.lua");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, """
            local Npc, entities = readym.shapes.Game.Npc, readym.entities
            local mod = {}
            function mod.start()
                for npc in entities.query(Npc) do
                    print(npc.hp, pcall(function() npc.hp = 1 end))
                    npc.level = 7
                    local kept = npc:keep()
                    print(pcall(function() kept.hp = 1 end))
                end
                print(pcall(entities.create, Npc))
            end
            return mod
            """.Replace("\r\n", "\n"));
        var (instance, code, message) = _host.Create(runtime, "Test.Bridged", Path.GetDirectoryName(path)!, path, schema);
        Assert.True(instance != 0, $"{code}: {message}");

        Assert.Equal((RmStatus.Ok, ""), _host.Phase(runtime, instance, RmPhase.Start));

        const string refused = "hp is held in a component of the SDK before, which SDK 2.0 mods read and cannot write yet";
        Assert.Equal(
            [$"12.5 false {refused}", $"false {refused}", "false entities.create: a mod cannot create entities of this shape"],
            _host.Log.Lines.Select(l => System.Text.RegularExpressions.Regex.Replace(l, @"Test\.Bridged/main\.lua:\d+: ", "")));
        Assert.Equal((12.5f, 7), (*(float*)data, *(int*)(data + 4)));
    }

    // --- Writing by recipe ----------------------------------------------------------------------------------------------

    // A component as a networked one of the SDK before lays it out: its two masks, then its fields
    [StructLayout(LayoutKind.Sequential)]
    private struct Lock
    {
        public byte Dirty, Api;
        public int Level;
        public float Wear;
    }

    [Fact]
    public void A_field_with_a_write_recipe_is_written_by_it_in_place_under_a_cursor_and_through_the_host_when_kept()
    {
        // As the relay describes a bridged shape whose fields can be written: the recipe's address in a field's sixth
        // place, and in its seventh the column of the component of times, here the second of the two
        var locks = _host.Ecs.DeclareShape(new ShapeSchema("Game.Lock", [new ShapeField("masks", ShapeKind.U16), new ShapeField("level", ShapeKind.I32), new ShapeField("wear", ShapeKind.F32)], 0) { Includes = [new IncludeSchema("Game.Times")] },
            SchemaTypes.Resolve([new SchemaSet([], [], []) { Mixins = [new MixinSchema("Game.Times", [new ShapeField("level_at", ShapeKind.U32), new ShapeField("wear_at", ShapeKind.U32)], 0)] }], out _));
        Assert.Equal(sizeof(Lock), _host.Ecs.ShapeSize("Game.Lock"));
        int id = _host.Ecs.ComponentId("Game.Lock"), timesId = _host.Ecs.ComponentId("Game.Times");
        var level = _host.Ecs.AllowWrite("Game.Lock", "level", new RmWriteRecipe { ValueOffset = 4, ValueSize = 4, Test = RmWriteRecipe.Exact, MaskSize = 1, Bit = 0, DirtyOffset = 0, ApiOffset = 1, TimeComponent = timesId, TimeOffset = 0 });
        var wear = _host.Ecs.AllowWrite("Game.Lock", "wear", new RmWriteRecipe { ValueOffset = 8, ValueSize = 4, Test = RmWriteRecipe.Scalar, Tolerance = 0.1f, MaskSize = 1, Bit = 1, DirtyOffset = 0, ApiOffset = 1, TimeComponent = timesId, TimeOffset = 4 });
        var schema = SdkSchemaComposer.Compose([
            global::ReadyM.Abi.Server.SdkSchema.Lua,
            $"return {{ __shapes = {{ structs = {{}}, enums = {{}}, shapes = {{ [\"Game.Lock\"] = {{ components = {{ {id}, {timesId} }}, fields = {{ "
            + $"level = {{ 1, 4, \"i32\", false, false, {level}, 2 }}, wear = {{ 1, 8, \"f32\", false, false, {wear}, 2 }} }} }} }} }} }}",
        ]);
        _host.Ecs.Create(locks.Shape);
        _host.Ecs.Create(locks.Shape);
        var rows = (Lock*)locks.Data;
        var times = (uint*)_host.Ecs.ColumnOf("Game.Lock", "Game.Times");
        rows[0].Wear = 50f;
        _host.Ecs.Clock = 777;

        var runtime = Runtime();
        var path = Path.Combine(_root, "Writes", "main.lua");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, """
            local Lock, entities = readym.shapes.Game.Lock, readym.entities
            local mod = {}
            function mod.start()
                local first = true
                for lock in entities.query(Lock) do
                    if first then
                        lock.level = 40          -- a change: the value, both bits, the time
                        lock.wear = 50.05        -- within the tolerance: nothing but the time
                        mod.kept = lock:keep()
                    end
                    first = false
                end
            end
            function mod.update()
                mod.kept.wear = 60               -- a kept entity: through the host, by the same recipe
                print(mod.kept.level, mod.kept.wear, pcall(function() mod.kept.level = "high" end))
            end
            return mod
            """.Replace("\r\n", "\n"));
        var (instance, code, message) = _host.Create(runtime, "Test.Writes", Path.GetDirectoryName(path)!, path, schema);
        Assert.True(instance != 0, $"{code}: {message}");

        Assert.Equal((RmStatus.Ok, ""), _host.Phase(runtime, instance, RmPhase.Start));

        Assert.Equal((40, 50f, (byte)1, (byte)1), (rows[0].Level, rows[0].Wear, rows[0].Dirty, rows[0].Api));   // level's bit alone
        Assert.Equal((777u, 777u), (times[0], times[1]));                                                          // both writes were made now
        Assert.Equal((0, (byte)0, 0u), (rows[1].Level, rows[1].Dirty, times[2]));                                 // the other row untouched
        Assert.Equal(0, _host.Ecs.HostWrites);                                                                     // in place: no host call

        _host.Ecs.Clock = 778;
        Assert.Equal((RmStatus.Ok, ""), _host.Phase(runtime, instance, RmPhase.Update));

        Assert.Equal((60f, (byte)3, (byte)3, 778u, 777u), (rows[0].Wear, rows[0].Dirty, rows[0].Api, times[1], times[0]));
        Assert.Equal(1, _host.Ecs.HostWrites);
        Assert.Equal(["40 60.0 false level is an integer, got string"], _host.Log.Lines.Select(l => System.Text.RegularExpressions.Regex.Replace(l, @"Test\.Writes/main\.lua:\d+: ", "")));
    }
}
