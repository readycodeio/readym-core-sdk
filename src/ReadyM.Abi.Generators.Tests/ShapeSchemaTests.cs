using ReadyM.Abi.LuaContracts;

namespace ReadyM.Abi.Generators.Tests;

// A shape's description: read from a Lua file without running it, in the order it is written; what makes a
// declaration unreadable, at its line; the one layout rule; and the same description as a file.
public sealed class ShapeSchemaTests
{
    [Fact]
    public void A_literal_table_is_read_in_the_order_it_is_written_whatever_surrounds_it()
    {
        var shapes = LuaShapeParser.Parse("""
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
            """, out var errors);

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
        var shapes = LuaShapeParser.Parse("""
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
            """, out var errors);

        Assert.Equal(
            [
                "2: Shape Mod.Computed: its fields must be a table written out here, name = \"kind\" pairs, so the server can read the shape before the mod runs",
                "3: Shape Undotted needs a dotted name, such as <Mod>.Undotted, so shapes of different mods never clash",
                "5: Shape Mod.BadKind: field team is \"table\", which is no kind a shape can hold: use bool, i8, u8, i16, u16, i32, u32, i64, u64, f32, f64 or string",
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
    public void A_shapes_file_reads_back_what_was_written_and_refuses_anything_else()
    {
        var shapes = LuaShapeParser.Parse("""
            readym.shape("Mod.Flag", { team = "i32", label = "string" })
            readym.shape("Mod.Marker", {})
            """, out _);

        var json = ShapeSchemaJson.Write(shapes);
        var read = ShapeSchemaJson.Read(json, out var errors);

        Assert.Empty(errors);
        Assert.Equal(["Mod.Flag", "Mod.Marker"], read.Select(s => s.Name));
        Assert.Equal(shapes[0].Fields, read[0].Fields);
        Assert.Contains("{ \"name\": \"Mod.Flag\", \"fields\": [{ \"name\": \"team\", \"kind\": \"i32\" }, { \"name\": \"label\", \"kind\": \"string\" }] }", json);

        ShapeSchemaJson.Read("""{ "shapes": [ { "name": "Mod.Bad", "fields": [ { "name": "x", "kind": "table" } ] } ] }""", out var badKind);
        Assert.Contains("field x is \"table\"", Assert.Single(badKind).Message);
        ShapeSchemaJson.Read("""{ "shapes": [ { "name": "Mod.Bad", "fields": [ { "name": "x", "type": "i32" } ] } ] }""", out var badField);
        Assert.Equal("Shape Mod.Bad: a field is not { \"name\": ..., \"kind\": ... }", Assert.Single(badField).Message);
        ShapeSchemaJson.Read("""[ "Mod.Flag" ]""", out var notEnvelope);
        Assert.StartsWith("A shapes file is { \"shapes\":", Assert.Single(notEnvelope).Message);
        Assert.Empty(ShapeSchemaJson.Read("""{ "shapes": [] }""", out var none));
        Assert.Empty(none);
    }
}
