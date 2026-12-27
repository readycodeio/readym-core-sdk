using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Derive.CSharp.Serialization.Network;

/// <summary>Network only: an id, or another INetSerializable, which needs nothing from the context.</summary>
internal sealed class IdSerializationImpl : SerializableTypeSerializationImplBase
{
    public override bool Supports(ITypeSymbol type)
        => SerializationHelper.IsINetSerializable(type);
}
