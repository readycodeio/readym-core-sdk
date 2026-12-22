using System.Collections.Generic;

namespace ReadyM.Abi.LuaContracts;

/// <summary>
/// A shape as no language owns it: a dotted name, its own fields in declared order, and the mixins it includes. The
/// host stores its own fields as one component under the shape's name, laid out by <see cref="ShapeLayout"/>, and each
/// mixin as another.
/// </summary>
#if RM_GENERATOR
internal
#else
public
#endif
sealed record ShapeSchema(string Name, IReadOnlyList<ShapeField> Fields, int Line)
{
    public IReadOnlyList<IncludeSchema> Includes { get; init; } = [];

    /// <summary>The shape this one is built on: it holds what that one holds, and is matched by a query for it.</summary>
    public string? Base { get; init; }

    /// <summary>
    /// Null for an SDK 2.0 shape, which the server holds under its own name. For one bridged from the SDK before: the
    /// full name of the server's component holding its own fields, or the empty text when it has none of its own and is
    /// only the mixins it includes.
    /// </summary>
    public string? Stored { get; init; }
}

/// <summary>
/// A mixin added to a shape by a mod that need not be the shape's: every entity of the shape holds it, and the shape
/// shows its fields as it shows those of a mixin it includes, under the prefix when there is one.
/// </summary>
#if RM_GENERATOR
internal
#else
public
#endif
sealed record ExtendSchema(string Shape, string Mixin, int Line, string Prefix = "");

/// <summary>
/// A mixin: fields under a dotted name, as a shape's, with no entity of its own. One component, named as the mixin,
/// which any shape may include; a query by a mixin matches every shape that does.
/// </summary>
#if RM_GENERATOR
internal
#else
public
#endif
sealed record MixinSchema(string Name, IReadOnlyList<ShapeField> Fields, int Line)
{
    /// <summary>Null for an SDK 2.0 mixin. For one bridged from the SDK before: the full name of the server's component holding it.</summary>
    public string? Stored { get; init; }
}

/// <summary>
/// A mixin a shape includes. The prefix, in snake_case, goes before each of the mixin's fields as the shape shows
/// them: <c>home</c> turns <c>x</c> into <c>home_x</c>.
/// </summary>
#if RM_GENERATOR
internal
#else
public
#endif
sealed record IncludeSchema(string Mixin, string Prefix = "");

/// <summary>
/// One field of a shape or a struct: its name as declared, in snake_case, and what it holds. <paramref name="Type"/> is
/// the struct or enum a <see cref="ShapeKind.Named"/> field holds, by its full name.
/// </summary>
#if RM_GENERATOR
internal
#else
public
#endif
sealed record ShapeField(string Name, ShapeKind Kind, string? Type = null)
{
    /// <summary>
    /// Whether entities are found by this field's value. Any number of a shape's or a mixin's fields may be, each on
    /// its own; only an integer, an enum or a string can. The host holds the index, so it is written through the host.
    /// </summary>
    public bool Indexed { get; init; }

    /// <summary>
    /// For a field of a shape that is not an SDK 2.0 one yet: where its value is today, as the path of the stored field
    /// in the server's own component, through nested values. Only the host reads it. Such a field is read by SDK 2.0
    /// mods and not written: a write would skip what makes it replicate.
    /// </summary>
    public string? Stored { get; init; }

    /// <summary>What the stored number is kept shifted by: the field's value is the stored number less this. A bridged field's only.</summary>
    public int Bias { get; init; }
}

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

    /// <summary>A struct or an enum some mod declares, named by the field's type; <see cref="SchemaTypes"/> says which.</summary>
    Named,
}

/// <summary>A struct a field may hold: plain data under a dotted name, its fields as a shape's are.</summary>
#if RM_GENERATOR
internal
#else
public
#endif
sealed record StructSchema(string Name, IReadOnlyList<ShapeField> Fields, int Line)
{
    /// <summary>
    /// The full name of the server's own type the struct is stored as, when it is bridged from the SDK before: its
    /// parts are where that type has them, each by its stored path, and it is as large as that type. Null for a struct
    /// laid out by the one rule. A bridged struct is a field of bridged shapes only.
    /// </summary>
    public string? Stored { get; init; }
}

/// <summary>An enum a field may hold: named whole numbers, stored as a 32-bit integer.</summary>
#if RM_GENERATOR
internal
#else
public
#endif
sealed record EnumSchema(string Name, IReadOnlyList<EnumValue> Values, int Line);

/// <summary>One value of an enum, its name in snake_case.</summary>
#if RM_GENERATOR
internal
#else
public
#endif
sealed record EnumValue(string Name, int Value);

/// <summary>What one file, one mod or one build declares.</summary>
#if RM_GENERATOR
internal
#else
public
#endif
sealed record SchemaSet(IReadOnlyList<ShapeSchema> Shapes, IReadOnlyList<StructSchema> Structs, IReadOnlyList<EnumSchema> Enums)
{
    public static readonly SchemaSet Empty = new([], [], []);

    public IReadOnlyList<MixinSchema> Mixins { get; init; } = [];

    public IReadOnlyList<ExtendSchema> Extends { get; init; } = [];

    /// <summary>The host's own schema, which alone declares names under ReadyM. Said by the file; believed of the host's file only.</summary>
    public bool Core { get; init; }

    public bool IsEmpty => Shapes.Count == 0 && Structs.Count == 0 && Enums.Count == 0 && Mixins.Count == 0 && Extends.Count == 0;
}

