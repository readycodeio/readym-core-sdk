using Microsoft.CodeAnalysis;
using ReadyM.Api.Saves.Database;

namespace ReadyM.Api.Generators.Saves.Columns;

/// <summary>An entity reference: the referenced entity's save id, NULL for none.</summary>
internal sealed class EntityRefColumnImpl : ISaveColumnMappingImpl
{
    public bool Supports(ITypeSymbol type) => SerializationHelper.IsEntity(type);

    public SaveColumnMap Map(ITypeSymbol type, string saveKey)
        => SaveColumnMap.Of(new SaveColumn(DatabaseNameHelper.Column(saveKey), "Guid", true));

    public void EmitWrite(SaveRowEmitContext context)
    {
        var id = context.NewVarName("id");
        context.AppendLine($"if (context.EntityRefId({context.Field}) is {{ }} {id}) row.Guid({id}); else row.Null();");
    }

    public void EmitRead(SaveRowEmitContext context)
    {
        context.AppendLine("if (row.IsNull())");
        context.AppendLine("{");
        context.AppendLine("    row.Null();");
        context.AppendLine($"    {context.Field} = default;");
        context.AppendLine("}");
        context.AppendLine("else");
        context.AppendLine("{");
        context.AppendLine($"    {context.Field} = context.ResolveEntityRef(row.Guid());");
        context.AppendLine("}");
    }
}
