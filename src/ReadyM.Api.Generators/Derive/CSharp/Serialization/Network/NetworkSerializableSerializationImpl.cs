using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Derive.CSharp.Serialization.Network;

/// <summary>Network only: an INetworkSerializable struct. A class would be read into null.</summary>
internal sealed class NetworkSerializableSerializationImpl : SerializableTypeSerializationImplBase
{
    public override bool Supports(ITypeSymbol type)
        => type.IsValueType && SerializationHelper.IsINetworkSerializable(type);
}
