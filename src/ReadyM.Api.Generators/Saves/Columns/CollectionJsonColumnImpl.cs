using Microsoft.CodeAnalysis;
using ReadyM.Api.Generators.Derive.CSharp;
using ReadyM.Api.Generators.Derive.CSharp.Serialization;

namespace ReadyM.Api.Generators.Saves.Columns;

/// <summary>A native list or dictionary: one JSON column through the same save code the JSON save emits for it.</summary>
internal sealed class CollectionJsonColumnImpl : JsonColumnImplBase
{
    public override bool Supports(ITypeSymbol type)
        => SerializationHelper.IsNativeList(type, out _) || SerializationHelper.IsNativeDictionary(type, out _, out _, out _);

    protected override void EmitWriteJson(SaveRowEmitContext context)
    {
        var emit = new CSharpEmitSerializeContext(
            context.BlockEmitState(),
            CSharpFieldSupportRegistry.EmitSerializeVisitor,
            CSharpFieldSupportRegistry.SaveCodec);
        emit.EmitSerializeVar(context.Field, context.Type);
    }

    protected override void EmitReadJson(SaveRowEmitContext context)
    {
        var emit = new CSharpEmitDeserializeContext(
            context.BlockEmitState(),
            CSharpFieldSupportRegistry.EmitDeserializeVisitor,
            CSharpFieldSupportRegistry.SaveCodec);
        emit.EmitDeserializeVar(context.Field, context.Type);
    }
}
