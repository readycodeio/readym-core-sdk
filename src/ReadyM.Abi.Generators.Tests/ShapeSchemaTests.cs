using ReadyM.Abi.LuaContracts;

namespace ReadyM.Abi.Generators.Tests;

// A shape's description: read from a Lua file without running it, in the order it is written; what makes a
// declaration unreadable, at its line; the one layout rule; and the same description as a file.
public sealed class ShapeSchemaTests
{
    [Fact]
    public void A_literal_table_is_read_in_the_order_it_is_written_whatever_surrounds_it()
    {
        var shapes = LuaSchemaParser.Parse("""
            local mod = {}
            -- local Old = readym.shape("TestMod3.Old", { gone = "i32" })
            local Flag = readym.shape("TestMod3.Flag", {
                team = "i32",       -- which side holds it
                captured = "bool",
                label = 'string';
                weight = "f64"
            })
            local Empty = readym . shape ( "TestMod3.Marker" , {} )
            return mod
            """, out var errors).Shapes;

        Assert.Empty(errors);
        Assert.Equal(["TestMod3.Flag", "TestMod3.Marker"], shapes.Select(s => s.Name));
        Assert.Equal(3, shapes[0].Line);
        Assert.Equal(
            [new ShapeField("team", ShapeKind.I32), new ShapeField("captured", ShapeKind.Bool), new ShapeField("label", ShapeKind.String), new ShapeField("weight", ShapeKind.F64)],
            shapes[0].Fields);
        Assert.Empty(shapes[1].Fields);
    }

    [Fact]
    public void A_declaration_the_server_cannot_read_is_an_error_at_its_line_and_the_shape_is_left_out()
    {
        var shapes = LuaSchemaParser.Parse("""
            local fields = { team = "i32" }
            readym.shape("Mod.Computed", fields)
            readym.shape("Undotted", { team = "i32" })
            readym.shape("Mod.BadKind", {
                team = "table",
            })
            readym.shape("Mod.NotText", { team = 5 })
            readym.shape("Mod.Pascal", { TeamId = "i32" })
            readym.shape("Mod.Twice", { team = "i32", team = "u8" })
            readym.shape("Mod.Open", { team = "i32"
            readym.shape("Mod.Good", { team = "i32" })
            readym.shape("Mod.Good", { team = "i32" })
            """, out var errors).Shapes;

        Assert.Equal(
            [
                "2: Shape Mod.Computed: its fields must be a table written out here, name = \"kind\" pairs, so the server can read it before the mod runs",
                "3: Shape Undotted needs a dotted name, such as <Mod>.Undotted, so declarations of different mods never clash",
                "5: Shape Mod.BadKind: field team is \"table\", which is nothing a field can hold: use bool, i8, u8, i16, u16, i32, u32, i64, u64, f32, f64, string, str64, str256, or the dotted name of a struct or an enum",
                "7: Shape Mod.NotText: team must be a kind in quotes, such as \"i32\", found '5 })'",
                "8: Shape Mod.Pascal: field TeamId must be snake_case",
                "9: Shape Mod.Twice: field team is declared twice",
                "11: Shape Mod.Open: expected '=' after readym",
                "12: Shape Mod.Good is declared twice",
            ],
            errors.Select(e => $"{e.Line}: {e.Message}"));
        Assert.Equal(["Mod.Good"], shapes.Select(s => s.Name));
    }

    [Theory]
    [InlineData("bool,i32,bool,f64", 24, "0,4,8,16")]       // each at its own alignment, the size padded to the widest
    [InlineData("u8,bool,i8", 3, "0,1,2")]                  // bytes pack, and a boolean is one
    [InlineData("i64,u16", 16, "0,8")]
    [InlineData("string,u8,string", 12, "0,4,8")]           // a string is a 4-byte identifier
    [InlineData("f32,u64,i16,u32", 24, "0,8,16,20")]
    [InlineData("", 1, "")]                                 // no field: still one byte, so an entity has a slot
    public void The_layout_is_the_one_a_C_compiler_gives_those_fields_in_that_order(string kinds, int size, string offsets)
    {
        var fields = kinds.Length == 0 ? [] : kinds.Split(',').Select((k, i) => new ShapeField("f" + i, ShapeLayout.TryKind(k, out var kind) ? kind : throw new InvalidOperationException(k))).ToList();

        Assert.Equal(size, ShapeLayout.Of(new ShapeSchema("T.S", fields, 1), out var actual));
        Assert.Equal(offsets, string.Join(",", actual));
    }

    [Fact]
    public void Structs_and_enums_are_declared_as_shapes_are_and_a_field_names_one_by_its_dotted_name()
    {
        var schema = LuaSchemaParser.Parse("""
            local Flag = readym.shape("Mod.Flag", { team = "Mod.Team", position = "Mod.Vector3", owner = "Other.Player" })
            local Vector3 = readym.struct("Mod.Vector3", { x = "f32", y = "f32", z = "f32" })
            local Team = readym.enum("Mod.Team", {
                red = 1,
                blue = 2;   -- the other side
                none = -1
            })
            """, out var errors);

        Assert.Empty(errors);
        Assert.Equal(
            [new ShapeField("team", ShapeKind.Named, "Mod.Team"), new ShapeField("position", ShapeKind.Named, "Mod.Vector3"), new ShapeField("owner", ShapeKind.Named, "Other.Player")],
            schema.Shapes.Single().Fields);
        Assert.Equal([new ShapeField("x", ShapeKind.F32), new ShapeField("y", ShapeKind.F32), new ShapeField("z", ShapeKind.F32)], schema.Structs.Single().Fields);
        Assert.Equal([new EnumValue("red", 1), new EnumValue("blue", 2), new EnumValue("none", -1)], schema.Enums.Single().Values);
        Assert.Equal(3, schema.Enums.Single().Line);
    }

    [Fact]
    public void An_enum_or_a_struct_the_server_cannot_read_is_an_error_at_its_line()
    {
        LuaSchemaParser.Parse("""
            readym.enum("Mod.Text", { red = "one" })
            readym.enum("Mod.Fraction", { red = 1.5 })
            readym.enum("Mod.Big", { red = 4000000000 })
            readym.enum("Mod.Empty", {})
            readym.enum("Mod.Twice", { red = 1, red = 2 })
            readym.struct("Mod.Twice", { x = "f32" })
            readym.struct("Mod.Bad", { x = "vector" })
            """, out var errors);

        Assert.Equal(
            [
                "1: Enum Mod.Text: red must be a whole number written out, found '\"one\" })'",
                "2: Enum Mod.Fraction: red must be a whole number written out, found '1.5 })'",
                "3: Enum Mod.Big: value red is 4000000000, which is no whole number of 32 bits",
                "1: Enum Mod.Empty has no values",
                "5: Enum Mod.Twice: value red is declared twice",
                "6: Struct Mod.Twice is declared twice",
                "7: Struct Mod.Bad: field x is \"vector\", which is nothing a field can hold: use bool, i8, u8, i16, u16, i32, u32, i64, u64, f32, f64, string, str64, str256, or the dotted name of a struct or an enum",
            ],
            errors.Select(e => $"{e.Line}: {e.Message}"));
    }

    [Fact]
    public void A_struct_is_laid_out_as_a_shape_is_and_aligned_as_its_widest_member_and_an_enum_is_four_bytes()
    {
        var schema = LuaSchemaParser.Parse("""
            readym.struct("Mod.Inner", { tag = "u8", weight = "f64" })
            readym.struct("Mod.Outer", { on = "bool", inner = "Mod.Inner", count = "u16" })
            readym.enum("Mod.Team", { red = 1 })
            readym.shape("Mod.Flag", { captured = "bool", team = "Mod.Team", small = "u8", outer = "Mod.Outer", last = "u8" })
            """, out _);
        var types = SchemaTypes.Resolve([schema], out var problems);

        Assert.Empty(problems);
        Assert.Equal(56, ShapeLayout.Of(schema.Shapes[0], types, out var offsets));   // Outer is 32 bytes aligned to 8; the last byte pads the whole to 8
        Assert.Equal("0,4,8,16,48", string.Join(",", offsets));
    }

    [Fact]
    public void Types_resolve_across_sets_and_what_cannot_be_laid_out_is_a_problem_of_its_declaration()
    {
        var mine = LuaSchemaParser.Parse("""
            readym.shape("Mine.Flag", { at = "Theirs.Vector3", who = "Nobody.Player" })
            readym.shape("Mine.Fine", { at = "Theirs.Vector3" })
            readym.struct("Mine.Loop", { next = "Mine.Back" })
            readym.struct("Mine.Back", { next = "Mine.Loop" })
            readym.shape("Mine.Looped", { loop = "Mine.Loop" })
            readym.enum("Theirs.Vector3", { x = 1 })
            """, out _);
        var theirs = LuaSchemaParser.Parse("""readym.struct("Theirs.Vector3", { x = "f32" })""", out _);

        var types = SchemaTypes.Resolve([theirs, mine], out var problems);

        Assert.NotNull(types.Struct("Theirs.Vector3"));
        Assert.Equal(
            [
                "Theirs.Vector3: The type Theirs.Vector3 is declared twice",
                "Mine.Flag: Shape Mine.Flag: field who is a Nobody.Player, a type nothing here declares",
                "Mine.Loop: Struct Mine.Loop holds itself, so it has no size",
                "Mine.Back: Struct Mine.Back holds itself, so it has no size",
                "Mine.Looped: Shape Mine.Looped: field loop is a Mine.Loop, which cannot be used",
            ],
            problems.Select(p => $"{p.Declaration}: {p.Message}"));
    }

    [Fact]
    public void A_fields_type_hash_changes_with_what_its_bytes_mean_and_not_with_a_new_enum_value()
    {
        static long Hash(string lua, string shape = "M.S", string field = "f")
        {
            var schema = LuaSchemaParser.Parse(lua, out var errors);
            Assert.Empty(errors);
            return ShapeLayout.TypeHash(schema.Shapes.Single(s => s.Name == shape).Fields.Single(f => f.Name == field), SchemaTypes.Resolve([schema], out _));
        }

        var plain = Hash("""readym.shape("M.S", { f = "i32" })""");
        Assert.Equal(plain, Hash("""readym.shape("M.S", { other = "u8", f = "i32" })"""));
        Assert.NotEqual(plain, Hash("""readym.shape("M.S", { f = "u32" })"""));

        var asEnum = Hash("""readym.enum("M.E", { a = 1 }) readym.shape("M.S", { f = "M.E" })""");
        Assert.NotEqual(plain, asEnum);
        Assert.Equal(asEnum, Hash("""readym.enum("M.E", { a = 1, b = 2 }) readym.shape("M.S", { f = "M.E" })"""));

        var asStruct = Hash("""readym.struct("M.V", { x = "f32" }) readym.shape("M.S", { f = "M.V" })""");
        Assert.NotEqual(asStruct, Hash("""readym.struct("M.V", { x = "f32", y = "f32" }) readym.shape("M.S", { f = "M.V" })"""));
        Assert.NotEqual(asStruct, Hash("""readym.struct("M.V", { x = "f64" }) readym.shape("M.S", { f = "M.V" })"""));
    }

    [Fact]
    public void A_schema_file_reads_back_what_was_written_and_refuses_anything_else()
    {
        var schema = LuaSchemaParser.Parse("""
            readym.struct("Mod.Vector3", { x = "f32", y = "f32" })
            readym.enum("Mod.Team", { red = 1, none = -1 })
            readym.shape("Mod.Flag", { team = "Mod.Team", label = "string", at = "Mod.Vector3" })
            readym.shape("Mod.Marker", {})
            """, out _);

        var json = ShapeSchemaJson.Write(schema);
        var read = ShapeSchemaJson.Read(json, out var errors);

        Assert.Empty(errors);
        Assert.Equal(["Mod.Flag", "Mod.Marker"], read.Shapes.Select(s => s.Name));
        Assert.Equal(schema.Shapes[0].Fields, read.Shapes[0].Fields);
        Assert.Equal(schema.Structs[0].Fields, read.Structs.Single().Fields);
        Assert.Equal(schema.Enums[0].Values, read.Enums.Single().Values);
        Assert.Contains("{ \"name\": \"Mod.Flag\", \"fields\": [{ \"name\": \"team\", \"kind\": \"Mod.Team\" }, { \"name\": \"label\", \"kind\": \"string\" }, { \"name\": \"at\", \"kind\": \"Mod.Vector3\" }] }", json);
        Assert.Contains("{ \"name\": \"Mod.Team\", \"values\": [{ \"name\": \"red\", \"value\": 1 }, { \"name\": \"none\", \"value\": -1 }] }", json);

        // Any spacing and member order, and a list left out
        var loose = ShapeSchemaJson.Read("{\n \"shapes\":[{\"fields\":[{\"kind\":\"i32\",\"name\":\"x\"}],\n\"name\":\"Mod.Loose\"}]}", out var looseErrors);
        Assert.Empty(looseErrors);
        Assert.Equal([new ShapeField("x", ShapeKind.I32)], loose.Shapes.Single().Fields);
        Assert.Equal(2, loose.Shapes.Single().Line);

        static string Only(string json)
        {
            ShapeSchemaJson.Read(json, out var found);
            return Assert.Single(found).Message;
        }

        Assert.Contains("field x is \"table\"", Only("""{ "shapes": [ { "name": "Mod.Bad", "fields": [ { "name": "x", "kind": "table" } ] } ] }"""));
        Assert.Equal("Shape Mod.Bad: one of its fields is not { \"name\": ..., \"kind\": ... }", Only("""{ "shapes": [ { "name": "Mod.Bad", "fields": [ { "name": "x", "type": "i32" } ] } ] }"""));
        Assert.Equal("Enum Mod.Bad: one of its values is not { \"name\": ..., \"value\": ... }", Only("""{ "enums": [ { "name": "Mod.Bad", "values": [ { "name": "x", "value": 1.5 } ] } ] }"""));
        Assert.StartsWith("A schema file is an object", Only("""[ "Mod.Flag" ]"""));
        Assert.Equal("A schema file holds \"structs\", \"enums\", \"mixins\" and \"shapes\", not \"tables\"", Only("""{ "tables": [] }"""));
        Assert.Equal("The schema file is not JSON: expected ','", Only("""{ "shapes": [ { "name": "Mod.Bad" "fields": [] } ] }"""));
        Assert.True(ShapeSchemaJson.Read("""{ "shapes": [] }""", out var none).IsEmpty);
        Assert.Empty(none);
    }

    [Fact]
    public void A_mixin_is_declared_as_a_shape_is_and_a_bare_name_in_a_shapes_table_includes_one()
    {
        var schema = LuaSchemaParser.Parse("""
            local Guarded = readym.mixin("Mod.Guarded", { guards = "i32", alert = "bool" })
            local Flag = readym.shape("Mod.Flag", {
                "Mod.Guarded",
                number = "i64",
                'Other.Owned';
                at = "ReadyM.Vector3",
            })
            readym.struct("Mod.Bad", { "Mod.Guarded", x = "i32" })
            """, out var errors);

        Assert.Equal(["8: Struct Mod.Bad: \"Mod.Guarded\" has no field name before it; only a shape includes mixins"], errors.Select(e => $"{e.Line}: {e.Message}"));
        Assert.Equal([new ShapeField("guards", ShapeKind.I32), new ShapeField("alert", ShapeKind.Bool)], schema.Mixins.Single().Fields);
        var flag = schema.Shapes.Single();
        Assert.Equal([new IncludeSchema("Mod.Guarded"), new IncludeSchema("Other.Owned")], flag.Includes);
        Assert.Equal([new ShapeField("number", ShapeKind.I64), new ShapeField("at", ShapeKind.Named, "ReadyM.Vector3")], flag.Fields);

        // The file form carries the same, a prefix too
        var withPrefix = new SchemaSet([flag with { Includes = [new IncludeSchema("Mod.Guarded", "left"), new IncludeSchema("Other.Owned")] }], [], []) { Mixins = schema.Mixins };
        var read = ShapeSchemaJson.Read(ShapeSchemaJson.Write(withPrefix), out var jsonErrors);
        Assert.Empty(jsonErrors);
        Assert.Equal(withPrefix.Shapes[0].Includes, read.Shapes.Single().Includes);
        Assert.Equal(schema.Mixins[0].Fields, read.Mixins.Single().Fields);
    }

    [Fact]
    public void A_shape_is_its_own_component_and_one_per_included_mixin_and_the_cores_types_are_always_in_reach()
    {
        var mine = LuaSchemaParser.Parse("""
            readym.mixin("Mod.Guarded", { guards = "i32", x = "f32" })
            readym.shape("Mod.Flag", { "Mod.Guarded", "Other.Home", at = "ReadyM.Vector3" })
            readym.shape("Mod.Marker", { "Mod.Guarded" })
            """, out _);
        var theirs = ShapeSchemaJson.Read("""{ "mixins": [ { "name": "Other.Home", "fields": [ { "name": "spin", "kind": "ReadyM.Quaternion" } ] } ] }""", out _);
        var types = SchemaTypes.Resolve([mine, theirs], out var problems);

        Assert.Empty(problems);
        var flag = ShapeLayout.ComponentsOf(mine.Shapes[0], types);
        Assert.Equal(["Mod.Flag", "Mod.Guarded", "Other.Home"], flag.Select(c => c.Component));
        Assert.Equal(["at", "guards", "x", "spin"], flag.SelectMany(c => c.ShownAs));
        Assert.Equal([12, 8, 16], flag.Select(c => ShapeLayout.Of(c.Fields, types, out _, out _)));
        // A shape with no field of its own still has its component: it is what tells it from another with the same mixins
        Assert.Equal(["Mod.Marker", "Mod.Guarded"], ShapeLayout.ComponentsOf(mine.Shapes[1], types).Select(c => c.Component));
    }

    [Fact]
    public void An_include_that_cannot_hold_is_a_problem_of_its_shape_and_a_name_under_ReadyM_is_the_cores()
    {
        var schema = LuaSchemaParser.Parse("""
            readym.mixin("Mod.Guarded", { guards = "i32" })
            readym.mixin("Mod.Watch", { guards = "u8" })
            readym.mixin("Mod.Broken", { who = "Nobody.Player" })
            readym.shape("Mod.Missing", { "Mod.Nowhere" })
            readym.shape("Mod.Twice", { "Mod.Guarded", "Mod.Guarded" })
            readym.shape("Mod.Clash", { "Mod.Guarded", "Mod.Watch" })
            readym.shape("Mod.Own", { "Mod.Guarded", guards = "i32" })
            readym.shape("Mod.OnBroken", { "Mod.Broken" })
            readym.struct("ReadyM.Vector3", { x = "f64" })
            """, out _);

        SchemaTypes.Resolve([schema], out var problems);

        Assert.Equal(
            [
                "ReadyM.Vector3: ReadyM.Vector3: names under ReadyM are the core's",
                "Mod.Broken: Mixin Mod.Broken: field who is a Nobody.Player, a type nothing here declares",
                "Shape Mod.Missing includes Mod.Nowhere, a mixin nothing here declares",
                "Shape Mod.Twice includes Mod.Guarded twice: an entity holds a mixin once",
                "Shape Mod.Clash would show two fields as guards: include Mod.Watch with a prefix",
                "Shape Mod.Own would show two fields as guards: include Mod.Guarded with a prefix",
                "Shape Mod.OnBroken includes Mod.Broken, which cannot be used",
            ],
            problems.Select(p => p.Message.StartsWith("Shape ") ? p.Message : $"{p.Declaration}: {p.Message}"));
    }

    [Fact]
    public void Options_state_what_is_indexed_and_what_a_shape_is_built_on_and_an_extension_adds_a_mixin_to_any_shape()
    {
        var schema = LuaSchemaParser.Parse("""
            local Guarded = readym.mixin("Mod.Guarded", { guards = "i32", post = "string" }, { index = "post" })
            local Flag = readym.shape("Mod.Flag", { number = "i32", label = "string", height = "f32" }, {
                index = { "number", "label" },
            })
            local Banner = readym.shape("Mod.Banner", { "Mod.Guarded", width = "i32" }, { base = "Mod.Flag" })
            readym.extend("Mod.Flag", "Other.Trapped")
            readym.shape("Mod.BadOption", { x = "i32" }, { colour = "red" })
            readym.shape("Mod.BadIndex", { x = "i32" }, { index = { "y" } })
            readym.mixin("Mod.BadMixin", { x = "i32" }, { base = "Mod.Flag" })
            """, out var errors);

        Assert.Equal(
            [
                "7: Shape Mod.BadOption: colour is no option: a shape's are index and base",
                "8: Shape Mod.BadIndex: index names y, which is no field of its own",
                "9: Mixin Mod.BadMixin: base is no option: a mixin's is index",
            ],
            errors.Select(e => $"{e.Line}: {e.Message}"));
        Assert.Equal(["number", "label"], schema.Shapes[0].Fields.Where(f => f.Indexed).Select(f => f.Name));
        Assert.Equal(["post"], schema.Mixins.Single().Fields.Where(f => f.Indexed).Select(f => f.Name));
        Assert.Equal("Mod.Flag", schema.Shapes[1].Base);
        Assert.Equal([new ExtendSchema("Mod.Flag", "Other.Trapped", 6)], schema.Extends.Select(e => e with { Line = 6 }));

        // The file form carries all of it
        var read = ShapeSchemaJson.Read(ShapeSchemaJson.Write(schema), out var jsonErrors);
        Assert.Empty(jsonErrors);
        Assert.Equal(schema.Shapes[0].Fields, read.Shapes[0].Fields);
        Assert.Equal(("Mod.Flag", new IncludeSchema("Mod.Guarded")), (read.Shapes[1].Base, read.Shapes[1].Includes.Single()));
        Assert.Equal(schema.Mixins[0].Fields, read.Mixins.Single().Fields);
        Assert.Equal(("Mod.Flag", "Other.Trapped"), (read.Extends.Single().Shape, read.Extends.Single().Mixin));
    }

    [Fact]
    public void A_shape_built_on_another_holds_what_it_holds_and_what_extends_a_shape_shows_on_it()
    {
        var mine = LuaSchemaParser.Parse("""
            readym.mixin("Mod.Guarded", { guards = "i32" })
            readym.mixin("Mod.Trapped", { damage = "i32" })
            readym.shape("Mod.Chest", { "Mod.Guarded", gold = "i32" })
            readym.shape("Mod.Strongbox", { "Mod.Guarded", plating = "i32" }, { base = "Mod.Chest" })
            readym.extend("Mod.Chest", "Mod.Trapped")
            readym.mixin("Mod.Hoard", { gold = "i64", weight = "f32" })
            readym.extend("Mod.Chest", "Mod.Hoard")              -- gold: the chest shows one already
            readym.extend("Mod.Strongbox", "Mod.Hoard", "hoard") -- under a prefix it fits
            readym.shape("Mod.Loop", { x = "i32" }, { base = "Mod.Loop" })
            readym.shape("Mod.Orphan", { x = "i32" }, { base = "Mod.Nowhere" })
            readym.shape("Mod.Floaty", { x = "f32" }, { index = "x" })
            readym.extend("Mod.Nowhere", "Mod.Trapped")
            """, out var errors);
        Assert.Empty(errors);
        var types = SchemaTypes.Resolve([mine], out var problems);

        Assert.Equal(
            [
                "Shape Mod.Floaty: field x cannot be indexed: an index takes a whole number, an enum or a string",
                "Shape Mod.Loop is built on itself",
                "Shape Mod.Orphan is built on Mod.Nowhere, a shape nothing here declares",
                "Mod.Trapped extends Mod.Nowhere, a shape nothing here declares",
                "Mod.Hoard extends Mod.Chest, which shows a field gold already: extend it with a prefix",
            ],
            problems.Select(p => p.Message));
        var strongbox = mine.Shapes.Single(s => s.Name == "Mod.Strongbox");
        // What extends the chest shows on the chest, and on the strongbox built on it; the strongbox's own extension
        // under its prefix
        Assert.Equal(["Mod.Strongbox", "Mod.Chest", "Mod.Guarded", "Mod.Trapped", "Mod.Hoard"], ShapeLayout.ComponentsOf(strongbox, types).Select(c => c.Component));
        Assert.Equal(["plating", "gold", "guards", "damage", "hoard_gold", "hoard_weight"], ShapeLayout.ComponentsOf(strongbox, types).SelectMany(c => c.ShownAs));
        Assert.Equal(["gold", "guards", "damage"], ShapeLayout.ComponentsOf(mine.Shapes.Single(s => s.Name == "Mod.Chest"), types).SelectMany(c => c.ShownAs));
        Assert.Equal(["Mod.Chest", "Mod.Guarded", "Mod.Trapped"], ShapeLayout.HeldBy(mine.Shapes.Single(s => s.Name == "Mod.Chest"), types));
    }

    [Fact]
    public void A_bridged_declaration_says_where_it_is_stored_and_a_shape_with_nothing_of_its_own_is_only_its_mixins()
    {
        var read = ShapeSchemaJson.Read("""
            { "mixins": [ { "name": "Game.Vitals", "stored": "Some.VitalsComponent",
                            "fields": [ { "name": "hp", "kind": "f32", "stored": "_hp" }, { "name": "base_id", "kind": "u32", "stored": "_baseId.FormId.<Value>k__BackingField" } ] } ],
              "shapes": [ { "name": "Game.Door", "stored": "", "fields": [], "includes": [ { "mixin": "Game.Vitals", "prefix": "" } ] },
                          { "name": "Game.Item", "stored": "Some.StackComponent", "fields": [ { "name": "count", "kind": "i32", "stored": "_count" } ] } ] }
            """, out var errors);

        Assert.Empty(errors);
        Assert.Equal(("Some.VitalsComponent", "_hp", "_baseId.FormId.<Value>k__BackingField"), (read.Mixins[0].Stored, read.Mixins[0].Fields[0].Stored, read.Mixins[0].Fields[1].Stored));
        Assert.Equal(("", "Some.StackComponent", "_count"), (read.Shapes[0].Stored, read.Shapes[1].Stored, read.Shapes[1].Fields[0].Stored));

        var types = SchemaTypes.Resolve([read], out var problems);
        Assert.Empty(problems);
        Assert.Equal(["Game.Vitals"], ShapeLayout.ComponentsOf(read.Shapes[0], types).Select(c => c.Component));   // no component of its own
        Assert.Equal(["Game.Item"], ShapeLayout.ComponentsOf(read.Shapes[1], types).Select(c => c.Component));

        // And it is written as it was read
        var again = ShapeSchemaJson.Read(ShapeSchemaJson.Write(read), out var againErrors);
        Assert.Empty(againErrors);
        Assert.Equal(read.Mixins[0].Fields, again.Mixins[0].Fields);
        Assert.Equal((read.Shapes[0].Stored, read.Shapes[1].Stored, read.Mixins[0].Stored), (again.Shapes[0].Stored, again.Shapes[1].Stored, again.Mixins[0].Stored));
    }
}
