using System.Collections.Generic;

namespace ReadyM.Abi.LuaContracts;

/// <summary>
/// A shape as no language owns it: a dotted name and its fields in declared order. The host stores one component per
/// shape, laid out by <see cref="ShapeLayout"/>.
/// </summary>
#if RM_GENERATOR
internal
#else
public
#endif
sealed record ShapeSchema(string Name, IReadOnlyList<ShapeField> Fields, int Line);

/// <summary>One field of a shape: its name as declared, in snake_case, and what it holds.</summary>
#if RM_GENERATOR
internal
#else
public
#endif
sealed record ShapeField(string Name, ShapeKind Kind);

/// <summary>What a public shape's field may hold: a blittable value, a boolean as one byte, or a string the host keeps.</summary>
#if RM_GENERATOR
internal
#else
public
#endif
enum ShapeKind
{
    Bool,
    I8,
    U8,
    I16,
    U16,
    I32,
    U32,
    I64,
    U64,
    F32,
    F64,

    /// <summary>Stored as a 4-byte identifier of text the host keeps.</summary>
    String,
}
