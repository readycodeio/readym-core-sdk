using System.Linq;
using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Saves.Columns;

/// <summary>A type with its own save code: one JSON column through its <c>WriteSave</c> and <c>ReadSave</c>.</summary>
internal sealed class OwnSaveCodeJsonColumnImpl : JsonColumnImplBase
{
    // A [DeriveSaveSerializable] type of this assembly gets ISaveSerializable from generated code this generator does not see.
    public override bool Supports(ITypeSymbol type)
        => type.AllInterfaces.Any(i => i.Name == "ISaveSerializable" && i.ContainingNamespace.ToDisplayString() == "ReadyM.Api.Saves")
           || AttributeUtils.HasAttribute(type, "DeriveSaveSerializableAttribute");

    protected override void EmitWriteJson(SaveRowEmitContext context)
        => context.AppendLine($"    {context.Field}.WriteSave(writer, context);");

    protected override void EmitReadJson(SaveRowEmitContext context)
        => context.AppendLine($"    {context.Field}.ReadSave(reader, context);");
}
