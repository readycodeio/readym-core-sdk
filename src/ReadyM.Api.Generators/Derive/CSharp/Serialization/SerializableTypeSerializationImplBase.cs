using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Derive.CSharp.Serialization;

/// <summary>A value that writes and reads itself. The impls differ only in which types they support.</summary>
internal abstract class SerializableTypeSerializationImplBase : CSharpTypeSerializationImplBase
{
    protected override void EmitSerialize(ITypeSymbol symbol, CSharpEmitSerializeContext context)
        => context.Codec.WriteSerializable(context);

    protected override void EmitDeserialize(ITypeSymbol symbol, CSharpEmitDeserializeContext context)
        => context.Codec.ReadSerializable(context);
}
