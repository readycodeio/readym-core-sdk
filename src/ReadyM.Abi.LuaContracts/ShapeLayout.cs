using System;
using System.Collections.Generic;

namespace ReadyM.Abi.LuaContracts;

/// <summary>
/// The one rule from a shape's description to its bytes, shared by everything that reads or writes one: fields in
/// declared order, each at its natural alignment, the size padded to the widest field's; a struct is laid out the same
/// way and aligned as its widest member, an enum is a 32-bit integer. The layout a C compiler gives a struct with those
/// fields.
/// </summary>
#if RM_GENERATOR
internal
#else
public
#endif
static class ShapeLayout
{
    private static readonly Dictionary<string, ShapeKind> ByName = new(StringComparer.Ordinal)
    {
        ["bool"] = ShapeKind.Bool, ["i8"] = ShapeKind.I8, ["u8"] = ShapeKind.U8, ["i16"] = ShapeKind.I16, ["u16"] = ShapeKind.U16,
        ["i32"] = ShapeKind.I32, ["u32"] = ShapeKind.U32, ["i64"] = ShapeKind.I64, ["u64"] = ShapeKind.U64,
        ["f32"] = ShapeKind.F32, ["f64"] = ShapeKind.F64, ["string"] = ShapeKind.String,
    };

    /// <summary>The kinds a declaration may name, for an error that lists them.</summary>
    public const string KindNames = "bool, i8, u8, i16, u16, i32, u32, i64, u64, f32, f64, string, or the dotted name of a struct or an enum";

    public static bool TryKind(string name, out ShapeKind kind) => ByName.TryGetValue(name, out kind);

    /// <summary>The kind as a declaration and the Lua runtime's field table spell it.</summary>
    public static string NameOf(ShapeKind kind) => kind switch
    {
        ShapeKind.Bool => "bool", ShapeKind.I8 => "i8", ShapeKind.U8 => "u8", ShapeKind.I16 => "i16", ShapeKind.U16 => "u16",
        ShapeKind.I32 => "i32", ShapeKind.U32 => "u32", ShapeKind.I64 => "i64", ShapeKind.U64 => "u64",
        ShapeKind.F32 => "f32", ShapeKind.F64 => "f64", ShapeKind.String => "string",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), "A named type has no kind name of its own"),
    };

    /// <summary>A field's size in bytes, which is also its alignment.</summary>
    public static int SizeOf(ShapeKind kind) => kind switch
    {
        ShapeKind.Bool or ShapeKind.I8 or ShapeKind.U8 => 1,
        ShapeKind.I16 or ShapeKind.U16 => 2,
        ShapeKind.I64 or ShapeKind.U64 or ShapeKind.F64 => 8,
        _ => 4,   // 32-bit values, and a string's identifier
    };

    /// <summary>The shape's size and each field's offset, in field order. A shape with no field takes one byte.</summary>
    public static int Of(ShapeSchema shape, out int[] offsets) => Of(shape.Fields, SchemaTypes.None, out offsets, out _);

    public static int Of(ShapeSchema shape, SchemaTypes types, out int[] offsets) => Of(shape.Fields, types, out offsets, out _);

    /// <summary>The same for any list of fields, a struct's too, with the alignment the whole takes.</summary>
    public static int Of(IReadOnlyList<ShapeField> fields, SchemaTypes types, out int[] offsets, out int alignment)
    {
        offsets = new int[fields.Count];
        int position = 0, widest = 1;
        for (var i = 0; i < offsets.Length; i++)
        {
            var size = SizeOf(fields[i], types, out var align);
            position = (position + align - 1) / align * align;
            offsets[i] = position;
            position += size;
            widest = Math.Max(widest, align);
        }

        alignment = widest;
        return Math.Max(1, (position + widest - 1) / widest * widest);
    }

    /// <summary>
    /// The components an entity of the shape holds: its own fields first, under the shape's name, which every shape has
    /// even with no field so that it is told apart from another including the same mixins; then each included mixin
    /// under the mixin's name. Each field with the name the shape shows it by.
    /// </summary>
    public static List<(string Component, IReadOnlyList<ShapeField> Fields, List<string> ShownAs)> ComponentsOf(ShapeSchema shape, SchemaTypes types)
    {
        var components = new List<(string, IReadOnlyList<ShapeField>, List<string>)>
        {
            (shape.Name, shape.Fields, System.Linq.Enumerable.ToList(System.Linq.Enumerable.Select(shape.Fields, f => f.Name))),
        };
        foreach (var include in shape.Includes)
        {
            var mixin = types.Mixin(include.Mixin) ?? throw new InvalidOperationException($"Shape {shape.Name} includes {include.Mixin}, which was never resolved");
            components.Add((mixin.Name, mixin.Fields, System.Linq.Enumerable.ToList(System.Linq.Enumerable.Select(mixin.Fields, f => SchemaTypes.Shown(include, f)))));
        }

        return components;
    }

    /// <summary>A field's size and alignment. The types must have resolved: a struct nobody declares has no size.</summary>
    public static int SizeOf(ShapeField field, SchemaTypes types, out int alignment)
    {
        if (field.Kind != ShapeKind.Named || types.Enum(field.Type) is not null)
            return alignment = SizeOf(field.Kind == ShapeKind.Named ? ShapeKind.I32 : field.Kind);

        var inner = types.Struct(field.Type) ?? throw new InvalidOperationException($"Field {field.Name} is a {field.Type}, which was never resolved");
        return Of(inner.Fields, types, out _, out alignment);
    }

    /// <summary>The field's kind as the Lua runtime's field table spells it: an enum is its integer, a struct its name.</summary>
    public static string RuntimeKind(ShapeField field, SchemaTypes types) =>
        field.Kind != ShapeKind.Named ? NameOf(field.Kind) : types.Enum(field.Type) is not null ? "i32" : field.Type!;

    /// <summary>The field's kind as a declaration spells it.</summary>
    public static string DeclaredKind(ShapeField field) => field.Kind == ShapeKind.Named ? field.Type! : NameOf(field.Kind);

    /// <summary>
    /// What a consumer built against a field depends on, as one number: its kind, an enum's name, or a struct's name and
    /// the same of each of its fields, to any depth. Another number means the field's bytes mean something else now.
    /// Adding a value to an enum does not change it.
    /// </summary>
    public static long TypeHash(ShapeField field, SchemaTypes types) => unchecked((long)FnId.Of(Describe(field, types)));

    private static string Describe(ShapeField field, SchemaTypes types)
    {
        if (field.Kind != ShapeKind.Named)
            return NameOf(field.Kind);

        if (types.Enum(field.Type) is not null)
            return "enum " + field.Type;

        var inner = types.Struct(field.Type) ?? throw new InvalidOperationException($"Field {field.Name} is a {field.Type}, which was never resolved");
        return "struct " + inner.Name + "{" + string.Join(",", System.Linq.Enumerable.Select(inner.Fields, f => f.Name + ":" + Describe(f, types))) + "}";
    }
}
