using System.Linq;
using Microsoft.CodeAnalysis;
using ReadyM.Api.Saves.Database;

namespace ReadyM.Api.Generators.Saves.Columns;

/// <summary>
/// A type marked <c>[SaveColumn(X)]</c>: its own save code writes one scalar into a column of type X. Guid and Json
/// hold no scalar, so they are refused.
/// </summary>
internal sealed class DeclaredColumnImpl : ISaveColumnMappingImpl
{
    public bool Supports(ITypeSymbol type) => Argument(type) is not null;

    public SaveColumnMap Map(ITypeSymbol type, string saveKey)
    {
        var argument = Argument(type)!.Value;
        var member = argument.Type?.GetMembers().OfType<IFieldSymbol>()
            .FirstOrDefault(f => f.HasConstantValue && Equals(f.ConstantValue, argument.Value))?.Name;
        if (member is null)
            return SaveColumnMap.Refused($"its [SaveColumn({argument.Value})] names no SaveColumnType member");
        if (member is "Guid" or "Json")
            return SaveColumnMap.Refused($"its [SaveColumn({member})] names a column type that holds no scalar");
        return SaveColumnMap.Of(new SaveColumn(DatabaseNameHelper.Column(saveKey), member, false));
    }

    public void EmitWrite(SaveRowEmitContext context)
    {
        context.AppendLine($"{context.Field}.WriteSave(row.ScalarColumn(), context);");
        context.AppendLine("row.EndScalarColumn();");
    }

    public void EmitRead(SaveRowEmitContext context)
    {
        context.AppendLine($"{context.Field}.ReadSave(row.ScalarColumn(), context);");
        context.AppendLine("row.EndScalarColumn();");
    }

    private static TypedConstant? Argument(ITypeSymbol type)
    {
        var attribute = type.GetAttributes().FirstOrDefault(a =>
            a.AttributeClass is { Name: "SaveColumnAttribute" } c && c.ContainingNamespace.ToDisplayString() == "ReadyM.Api.Saves");
        return attribute is { ConstructorArguments.Length: 1 } ? attribute.ConstructorArguments[0] : null;
    }
}
