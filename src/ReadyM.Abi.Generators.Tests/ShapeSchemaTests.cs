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
                "5: Shape Mod.BadKind: field team is \"table\", which is nothing a field can hold: use bool, i8, u8, i16, u16, i32, u32, i64, u64, f32, f64, string, or the dotted name of a struct or an enum",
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
                "7: Struct Mod.Bad: field x is \"vector\", which is nothing a field can hold: use bool, i8, u8, i16, u16, i32, u32, i64, u64, f32, f64, string, or the dotted name of a struct or an enum",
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
        Assert.Equal("A schema file holds \"structs\", \"enums\" and \"shapes\", not \"tables\"", Only("""{ "tables": [] }"""));
        Assert.Equal("The schema file is not JSON: expected ','", Only("""{ "shapes": [ { "name": "Mod.Bad" "fields": [] } ] }"""));
        Assert.True(ShapeSchemaJson.Read("""{ "shapes": [] }""", out var none).IsEmpty);
        Assert.Empty(none);
    }
}
