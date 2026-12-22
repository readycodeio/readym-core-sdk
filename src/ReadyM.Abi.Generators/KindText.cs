using System.Linq;

namespace ReadyM.Abi.Generators;

/// <summary>How each kind is spelled in generated C# and in the Lua schema, and how a value of it crosses.</summary>
internal static class KindText
{
    private const string Abi = "global::ReadyM.Abi";
    private const string Access = "global::ReadyM.SDK.Server.Entities.DeclaredShapeAccess";
    private const string HandleType = "ReadyM.SDK.Entities.EntityHandle";

    public static string CSharp(ExportParam p) => p.Kind == Kind.Fn
        ? p.FnParams.Length == 0 ? "global::System.Action" : $"global::System.Action<{string.Join(", ", p.FnParams.Select(CSharp))}>"
        : CSharp(p.Type);

    public static string Lua(ExportParam p) => p.Kind == Kind.Fn ? $"fn({string.Join(",", p.FnParams.Select(Lua))})" : Lua(p.Type);

    public static string CSharp(ExportType type) => type.CSharp.Length > 0 ? "global::" + type.CSharp : CSharp(type.Kind);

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

    /// <summary>The RmValue kind a value of it crosses as, which is also its factory and reader suffix.</summary>
    public static string Value(Kind kind) => kind switch
    {
        Kind.Bool => "Bool",
        Kind.I32 or Kind.Enum => "I32",
        Kind.U32 => "U32",
        Kind.I64 or Kind.Entity => "I64",
        Kind.F64 => "F64",
        Kind.Fn => "Ref",
        Kind.Bytes => "Bytes",
        _ => "Str",
    };

    public static string Lua(ExportType type) => type.Lua.Length > 0 ? type.Lua : Lua(type.Kind);

    public static string Lua(Kind kind) => kind switch
    {
        Kind.Void => "void",
        Kind.Bool => "bool",
        Kind.I32 or Kind.Enum => "i32",
        Kind.U32 => "u32",
        Kind.I64 => "i64",
        Kind.F64 => "f64",
        Kind.Bytes => "bytes",
        Kind.Entity => "entity",
        _ => "str",
    };

    /// <summary>The value read out of an RmValue expression. A string is read by the caller, which knows where it may live.</summary>
    public static string Read(ExportType type, string value) => type.Kind switch
    {
        Kind.Str => $"{value}.ReadString()",
        Kind.Bytes => $"{value}.ReadBytes<{CSharp(type)}>()",
        Kind.Enum => $"({CSharp(type)}){value}.ReadI32()",
        Kind.Entity when type.CSharp == HandleType => $"{Access}.EntityOf({value}.ReadI64())",
        Kind.Entity => $"{Access}.ShapeOf<{CSharp(type)}>({value}.ReadI64())",
        _ => $"{value}.Read{Value(type.Kind)}()",
    };

    /// <summary>
    /// The RmValue of an expression, for every kind but a string and a function, which need memory of their own.
    /// <paramref name="local"/> names a variable holding the value, whose address a struct crosses by.
    /// </summary>
    public static string Write(ExportType type, string local) => type.Kind switch
    {
        Kind.Bytes => $"{Abi}.RmValue.Bytes(&{local}, sizeof({CSharp(type)}))",
        Kind.Enum => $"{Abi}.RmValue.I32((int){local})",
        Kind.Entity => $"{Abi}.RmValue.I64({Access}.Identity({local}))",
        _ => $"{Abi}.RmValue.{Value(type.Kind)}({local})",
    };
}
