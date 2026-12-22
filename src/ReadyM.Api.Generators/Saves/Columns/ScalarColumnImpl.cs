using Microsoft.CodeAnalysis;
using ReadyM.Api.Saves.Database;

namespace ReadyM.Api.Generators.Saves.Columns;

/// <summary>
/// bool, an integer, a float, a string or an enum: one column. An unsigned integer takes the next signed size, ulong
/// keeps its bits; an enum is its underlying integer.
/// </summary>
internal sealed class ScalarColumnImpl : ISaveColumnMappingImpl
{
    public bool Supports(ITypeSymbol type) => ColumnType(type) is not null;

    public SaveColumnMap Map(ITypeSymbol type, string saveKey)
        => SaveColumnMap.Of(new SaveColumn(DatabaseNameHelper.Column(saveKey), ColumnType(type)!, false));

    public void EmitWrite(SaveRowEmitContext context)
        => context.AppendLine($"row.{context.Columns[0].Type}({WriteValue(context.Field, context.Type)});");

    public void EmitRead(SaveRowEmitContext context)
        => context.AppendLine($"{context.Field} = {ReadValue(context.Type, $"row.{context.Columns[0].Type}()")};");

    private static string? ColumnType(ITypeSymbol type) => SpecialTypeOf(type) switch
    {
        SpecialType.System_Boolean => "Boolean",
        SpecialType.System_SByte or SpecialType.System_Byte or SpecialType.System_Int16 => "Int16",
        SpecialType.System_UInt16 or SpecialType.System_Int32 => "Int32",
        SpecialType.System_UInt32 or SpecialType.System_Int64 or SpecialType.System_UInt64 => "Int64",
        SpecialType.System_Single => "Float32",
        SpecialType.System_Double => "Float64",
        SpecialType.System_String => "Text",
        _ => null,
    };

    private static SpecialType SpecialTypeOf(ITypeSymbol type)
        => type is INamedTypeSymbol { TypeKind: TypeKind.Enum, EnumUnderlyingType: { } underlying } ? underlying.SpecialType : type.SpecialType;

    // The value as the row takes it: an enum as its underlying integer, ulong with its bits kept.
    private static string WriteValue(string field, ITypeSymbol type)
    {
        var special = SpecialTypeOf(type);
        var value = type.TypeKind == TypeKind.Enum ? $"({SerializationHelper.GetSpecialTypeCSharpName(special)}){field}" : field;
        return special == SpecialType.System_UInt64 ? $"unchecked((long){value})" : value;
    }

    // The field's value from the row's: narrowed checked, so a value out of range throws; ulong with its bits kept.
    private static string ReadValue(ITypeSymbol type, string read)
    {
        var special = SpecialTypeOf(type);
        var keyword = SerializationHelper.GetSpecialTypeCSharpName(special);
        var value = special switch
        {
            SpecialType.System_UInt64 => $"unchecked((ulong){read})",
            SpecialType.System_Boolean or SpecialType.System_Int16 or SpecialType.System_Int32 or SpecialType.System_Int64
                or SpecialType.System_Single or SpecialType.System_Double or SpecialType.System_String => read,
            _ => $"checked(({keyword}){read})",
        };
        return type.TypeKind == TypeKind.Enum ? $"({DeriveCSharpUtils.FullyQualifiedTypeName(type)}){value}" : value;
    }
}
