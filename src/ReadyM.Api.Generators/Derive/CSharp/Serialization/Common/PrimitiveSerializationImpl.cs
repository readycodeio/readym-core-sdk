using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Derive.CSharp.Serialization.Common;

internal sealed class PrimitiveSerializationImpl : CSharpTypeSerializationImplBase
{
    // A pointer means nothing outside its process
    public override bool Supports(ITypeSymbol type)
        => SerializationHelper.IsSerializablePrimitive(type.SpecialType)
           && type.SpecialType is not (SpecialType.System_IntPtr or SpecialType.System_UIntPtr);

    protected override void EmitSerialize(ITypeSymbol symbol, CSharpEmitSerializeContext context)
        => context.Codec.WritePrimitive(context);

    protected override void EmitDeserialize(ITypeSymbol symbol, CSharpEmitDeserializeContext context)
        => context.Codec.ReadPrimitive(context);
}
