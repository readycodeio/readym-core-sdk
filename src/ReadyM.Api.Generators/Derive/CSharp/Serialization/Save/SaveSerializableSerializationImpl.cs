using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Derive.CSharp.Serialization.Save;

/// <summary>Saves only: an ISaveSerializable.</summary>
internal sealed class SaveSerializableSerializationImpl : SerializableTypeSerializationImplBase
{
    public override bool Supports(ITypeSymbol type)
        => SerializationHelper.IsISaveSerializable(type);
}
