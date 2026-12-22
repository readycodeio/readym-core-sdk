using Microsoft.CodeAnalysis;
using ReadyM.Api.Saves.Database;

namespace ReadyM.Api.Generators.Saves.Columns;

/// <summary>A native string: its text, then whether it is wide, so it reads back the same.</summary>
internal sealed class NativeStringColumnImpl : ISaveColumnMappingImpl
{
    public bool Supports(ITypeSymbol type) => SerializationHelper.IsNativeString(type, out _);

    public SaveColumnMap Map(ITypeSymbol type, string saveKey) => SaveColumnMap.Of(
        new SaveColumn(DatabaseNameHelper.Column(saveKey), "Text", false),
        new SaveColumn(DatabaseNameHelper.Column(saveKey + "_wide"), "Boolean", false));

    public void EmitWrite(SaveRowEmitContext context)
    {
        context.AppendLine($"row.Text({context.Field}.ToString());");
        context.AppendLine($"row.Boolean({context.Field}.IsWide);");
    }

    public void EmitRead(SaveRowEmitContext context)
    {
        var text = context.NewVarName("text");
        context.AppendLine($"var {text} = row.Text();");
        context.AppendLine($"{context.Field} = new {context.TypeName}({text}, row.Boolean());");
    }
}
