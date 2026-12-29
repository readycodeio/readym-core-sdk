using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Derive.CSharp.RpcParameters;

/// <summary>An IReadOnlyDictionary, read into a Dictionary that is a field of the handler class.</summary>
internal sealed class ReadOnlyDictionaryRpcParameterImpl : CSharpRpcParameterImplBase
{
    public override bool Supports(ITypeSymbol type)
        => type is INamedTypeSymbol { Name: "IReadOnlyDictionary", TypeArguments.Length: 2 }
           && type.ContainingNamespace.ToDisplayString() == "System.Collections.Generic";

    public override IEnumerable<ITypeSymbol> Values(ITypeSymbol type)
        => [KeyOf(type), ValueOf(type)];

    public override void EmitWrite(ITypeSymbol type, CSharpEmitRpcParameterContext context)
        => CSharpEmitRpcParameterContext.Codec.SerializeDictionary(
            context.SerializeContext, context.Name, NameOf(KeyOf(type)), NameOf(ValueOf(type)), (key, value) =>
            {
                context.SerializeContext.EmitSerializeVar(key, KeyOf(type));
                context.SerializeContext.EmitSerializeVar(value, ValueOf(type));
            });

    public override void EmitRead(ITypeSymbol type, CSharpEmitRpcParameterContext context)
    {
        context.AppendLine($"{context.Buffer} ??= new {BufferType(type)}();");
        CSharpEmitRpcParameterContext.Codec.DeserializeDictionary(
            context.DeserializeContext, context.Buffer, NameOf(KeyOf(type)), NameOf(ValueOf(type)), (key, value) =>
            {
                context.DeserializeContext.EmitDeserializeVar(key, KeyOf(type));
                context.DeserializeContext.EmitDeserializeVar(value, ValueOf(type));
            });
    }

    public override string Argument(CSharpEmitRpcParameterContext context)
        => context.Buffer;

    public override string BufferType(ITypeSymbol type)
        => $"global::System.Collections.Generic.Dictionary<{NameOf(KeyOf(type))}, {NameOf(ValueOf(type))}>";

    private static ITypeSymbol KeyOf(ITypeSymbol type)
        => ((INamedTypeSymbol)type).TypeArguments[0];

    private static ITypeSymbol ValueOf(ITypeSymbol type)
        => ((INamedTypeSymbol)type).TypeArguments[1];
}
