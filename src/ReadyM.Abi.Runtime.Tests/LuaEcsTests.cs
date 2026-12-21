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
                "true\t-3\t3\t-200\t4000000000\t1.5\t2.25\t7", "10\t-5000000000\tAnvil",
                "true\t-3\t4\t-200\t4000000000\t1.5\t2.25\t7", "20\t-5000000000\tBrüma",
                "true\t-3\t3\t-200\t4000000000\t1.5\t2.25\t7", "10\t-5000000000\tAnvil",
                "views\t1\tnil\tnil\tnil",   // one sub-view object for the whole loop, and nothing internal in readym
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

                for thing, master, name, place in entities.query(Thing):select("master", "place.name", "place") do
                    print(master, name, place.x, place == first, thing.level)
                end
            end
            return mod
            """);

        Assert.Equal((RmStatus.Ok, ""), _host.Phase(runtime, instance, RmPhase.Start));

        Assert.Equal(
            [
                "true\ttrue\ttrue\tfalse", "false\ttrue\ttrue\tfalse", "true\ttrue\ttrue\tfalse",
                "10\tAnvil",
                "3\tAnvil\t10\ttrue\t-200", "4\tBrüma\t20\tfalse\t-200", "3\tAnvil\t10\ttrue\t-200",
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

        Assert.Equal(["true\t4\tBrüma\ttrue", "true\ttrue\t9", "false\tfalse\tthe entity is gone"], _host.Log.Lines.Select(l => l.Replace("Test.Kept/main.lua:10: ", "")));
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
                $"false\t{ended}", $"false\t{ended}",
                "3\t10", "false\tthis shape has no field 'nope'",
                $"false\t{ended}", $"false\t{ended}", "3",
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

        Assert.Equal(["false\tTest.ModOwned/main.lua:8: this field's component is a mod's own, which Lua mods cannot read yet", "3\ttrue"], _host.Log.Lines);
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
        var declared = LuaShapeParser.Parse(FlagDeclaration, out var errors).Single();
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
                for _, weight, label in entities.query(Flag):select("weight", "label") do print(weight, label) end
            end
            return mod
            """);

        Assert.Equal((RmStatus.Ok, ""), _host.Phase(runtime, instance, RmPhase.Start));

        Assert.Equal(
            [
                "1\tfalse\tRed base\t2.5",
                "1\ttrue\tRed keep\t2.5", "2\tfalse\tBlue base\t0.0", "0\tfalse\t\t0.0",
                "10.0\tRed keep", "20.0\tBlue base", "0.0\t",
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
            ["true\tfalse\t1", "false\tentities.create: InvalidOperationException: An entity cannot be created while a query is open: create it after the loop.", "3\t2"],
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
                "false\tteam is an integer, got string",
                "false\tteam is an integer, got a number with a fraction",
                "false\tteam cannot hold 1099511627776: out of range",
                "false\tcaptured is a boolean, got number",
                "false\tlabel is a string, got number",
                "false\tweight is a number, got string",
                "false\tthis shape has no field 'nope'",
                "false\tthis shape has no field 'nope'",   // from entities.create: the helper drops the prefix up to the first colon
                "false\tteam is an integer, got string",
                "false\tthe server did not read Test.Unknown from this mod: declare it in the entry file, with its fields written out as a table in the call",
                "7",
            ],
            _host.Log.Lines);
        Assert.Equal(1, _host.Ecs.CountOf("Test.Flag"));   // neither failed create left its entity
        Assert.Equal(0, _host.Ecs.OpenQueries);
        _host.Destroy(runtime, instance);
    }
}
