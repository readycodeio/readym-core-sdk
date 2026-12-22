using Microsoft.CodeAnalysis;
using ReadyM.Api.Saves.Database;

namespace ReadyM.Api.Generators.Saves.Columns;

/// <summary>
/// One nullable JSON column, written and read by save code. NULL leaves the field as it is, as a key missing from a
/// JSON save does.
/// </summary>
internal abstract class JsonColumnImplBase : ISaveColumnMappingImpl
{
    public abstract bool Supports(ITypeSymbol type);

    public SaveColumnMap Map(ITypeSymbol type, string saveKey)
        => SaveColumnMap.Of(new SaveColumn(DatabaseNameHelper.Column(saveKey), "Json", true));

    public void EmitWrite(SaveRowEmitContext context)
    {
        context.AppendLine("{");
        context.AppendLine("    var writer = row.BeginJson();");
        EmitWriteJson(context);
        context.AppendLine("    row.EndJson();");
        context.AppendLine("}");
    }

    public void EmitRead(SaveRowEmitContext context)
    {
        context.AppendLine("if (row.IsNull())");
        context.AppendLine("{");
        context.AppendLine("    row.Null();");
        context.AppendLine("}");
        context.AppendLine("else");
        context.AppendLine("{");
        context.AppendLine("    var reader = row.BeginJson();");
        EmitReadJson(context);
        context.AppendLine("    row.EndJson();");
        context.AppendLine("}");
    }

    /// <summary>Writes the field to <c>writer</c>, inside the block <see cref="EmitWrite"/> opened.</summary>
    protected abstract void EmitWriteJson(SaveRowEmitContext context);

    /// <summary>Reads the field from <c>reader</c>, inside the block <see cref="EmitRead"/> opened.</summary>
    protected abstract void EmitReadJson(SaveRowEmitContext context);
}
