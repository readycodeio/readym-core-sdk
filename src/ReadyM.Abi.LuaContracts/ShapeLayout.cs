using System;
using System.Collections.Generic;

namespace ReadyM.Abi.LuaContracts;

/// <summary>
/// The one rule from a shape's description to its bytes, shared by everything that reads or writes one: fields in
/// declared order, each at its natural alignment, the size padded to the widest field's. The layout a C compiler gives a
/// struct with those fields.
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
    public const string KindNames = "bool, i8, u8, i16, u16, i32, u32, i64, u64, f32, f64 or string";

    public static bool TryKind(string name, out ShapeKind kind) => ByName.TryGetValue(name, out kind);

    /// <summary>The kind as a declaration and the Lua runtime's field table spell it.</summary>
    public static string NameOf(ShapeKind kind) => kind switch
    {
        ShapeKind.Bool => "bool", ShapeKind.I8 => "i8", ShapeKind.U8 => "u8", ShapeKind.I16 => "i16", ShapeKind.U16 => "u16",
        ShapeKind.I32 => "i32", ShapeKind.U32 => "u32", ShapeKind.I64 => "i64", ShapeKind.U64 => "u64",
        ShapeKind.F32 => "f32", ShapeKind.F64 => "f64", _ => "string",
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
    public static int Of(ShapeSchema shape, out int[] offsets)
    {
        offsets = new int[shape.Fields.Count];
        int position = 0, widest = 1;
        for (var i = 0; i < offsets.Length; i++)
        {
            var size = SizeOf(shape.Fields[i].Kind);
            position = (position + size - 1) / size * size;
            offsets[i] = position;
            position += size;
            widest = Math.Max(widest, size);
        }

        return Math.Max(1, (position + widest - 1) / widest * widest);
    }
}
