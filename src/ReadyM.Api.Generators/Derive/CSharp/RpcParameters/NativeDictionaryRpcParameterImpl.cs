using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using ReadyM.Api.Generators.Derive.CSharp.Serialization.Common;

namespace ReadyM.Api.Generators.Derive.CSharp.RpcParameters;

/// <summary>A NativeDictionary.ReadOnly. Its memory is a field of the handler class.</summary>
internal sealed class NativeDictionaryRpcParameterImpl : CSharpRpcParameterImplBase
{
    private static readonly NativeDictionarySerializationImpl Collection = new();

    public override bool Supports(ITypeSymbol type)
        => type is INamedTypeSymbol { Name: "ReadOnly", ContainingType: { } owner } && Collection.Supports(owner);

    public override IEnumerable<ITypeSymbol> Values(ITypeSymbol type)
        => [type.ContainingType.TypeArguments[0], type.ContainingType.TypeArguments[1]];

    public override void EmitWrite(ITypeSymbol type, CSharpEmitRpcParameterContext context)
    {
        using (context.WithCurrent(context.Name, type.ContainingType))
        {
            Collection.Visit(type.ContainingType, context.SerializeContext);
        }
    }

    public override void EmitRead(ITypeSymbol type, CSharpEmitRpcParameterContext context)
    {
        context.AppendLine($"{context.Buffer}.TryCreate(global::ReadyM.Native.LowLevel.AllocatorKind.Default);");
        using (context.WithCurrent(context.Buffer, type.ContainingType))
        {
            Collection.Visit(type.ContainingType, context.DeserializeContext);
        }
    }

    public override string Argument(CSharpEmitRpcParameterContext context)
        => $"{context.Buffer}.AsReadOnly()";

    public override string BufferType(ITypeSymbol type)
        => NameOf(type.ContainingType);

    public override void EmitDisposeBuffer(ITypeSymbol type, CSharpEmitRpcParameterContext context)
    {
        context.AppendLine($"if ({context.Buffer}.IsCreated)");
        using (context.WithIndent())
        {
            context.AppendLine($"{context.Buffer}.Dispose();");
        }
    }
}
