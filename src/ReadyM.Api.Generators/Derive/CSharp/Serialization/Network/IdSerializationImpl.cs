using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Derive.CSharp.Serialization.Network;

/// <summary>Network only: an id of ReadyM.Api, which is declared below INetworkSerializable and has extensions instead.</summary>
internal sealed class IdSerializationImpl : SerializableTypeSerializationImplBase
{
    public override bool Supports(ITypeSymbol type)
        => type.ContainingNamespace?.ToDisplayString() == "ReadyM.Api.Idents" && SerializationHelper.IsINetSerializable(type);
}
