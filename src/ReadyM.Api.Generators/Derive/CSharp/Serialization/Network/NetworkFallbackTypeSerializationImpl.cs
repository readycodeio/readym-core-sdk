using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Derive.CSharp.Serialization.Network;

/// <summary>Network only: a type that cannot be sent, for which the build error says what would make it one.</summary>
internal sealed class NetworkFallbackTypeSerializationImpl : FallbackTypeSerializationImpl
{
    protected override void EmitSerialize(ITypeSymbol symbol, CSharpEmitSerializeContext context)
        => context.AppendLine($"#error {context.Field}: type '{symbol.ToDisplayString()}' is not supported for serialization{Hint(symbol)}");

    protected override void EmitDeserialize(ITypeSymbol symbol, CSharpEmitDeserializeContext context)
        => context.AppendLine($"#error {context.Field}: type '{symbol.ToDisplayString()}' is not supported for deserialization{Hint(symbol)}");

    /// <summary>What to do about a type that cannot be sent, after the statement that it cannot. Empty when there is nothing to say.</summary>
    internal static string Hint(ITypeSymbol type)
    {
        if (type.IsReferenceType && SerializationHelper.IsINetworkSerializable(type))
            return ": it is a class, and what is sent has to be a struct";

        return SerializationHelper.IsINetSerializable(type) ? ": implement INetworkSerializable instead of INetSerializable" : string.Empty;
    }
}
