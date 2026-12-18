namespace ReadyM.Abi.Generators;

/// <summary>How each kind is spelled in generated C# and in the Lua schema.</summary>
internal static class KindText
{
    public static string CSharp(Kind kind) => kind switch
    {
        Kind.Void => "void",
        Kind.Bool => "bool",
        Kind.I32 => "int",
        Kind.U32 => "uint",
        Kind.I64 => "long",
        Kind.F64 => "double",
        _ => "string",
    };

    /// <summary>The RmValue factory and reader suffix: RmValue.U32(...), value.ReadU32().</summary>
    public static string Value(Kind kind) => kind switch
    {
        Kind.Bool => "Bool",
        Kind.I32 => "I32",
        Kind.U32 => "U32",
        Kind.I64 => "I64",
        Kind.F64 => "F64",
        _ => "Str",
    };

    public static string Lua(Kind kind) => kind switch
    {
        Kind.Void => "void",
        Kind.Bool => "bool",
        Kind.I32 => "i32",
        Kind.U32 => "u32",
        Kind.I64 => "i64",
        Kind.F64 => "f64",
        _ => "str",
    };
}
