using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Derive.CSharp.RpcParameters;

/// <summary>An IReadOnlyList, read into a List that is a field of the handler class.</summary>
internal sealed class ReadOnlyListRpcParameterImpl : CSharpRpcParameterImplBase
{
    public override bool Supports(ITypeSymbol type)
        => type.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IReadOnlyList_T;

    public override IEnumerable<ITypeSymbol> Values(ITypeSymbol type)
        => [ItemOf(type)];

    public override void EmitWrite(ITypeSymbol type, CSharpEmitRpcParameterContext context)
        => CSharpEmitRpcParameterContext.Codec.SerializeList(
            context.SerializeContext, context.Name, item => context.SerializeContext.EmitSerializeVar(item, ItemOf(type)));

    public override void EmitRead(ITypeSymbol type, CSharpEmitRpcParameterContext context)
    {
        context.AppendLine($"{context.Buffer} ??= new {BufferType(type)}();");
        CSharpEmitRpcParameterContext.Codec.DeserializeCollection(context.DeserializeContext, context.Buffer, () =>
        {
            var item = context.MethodState.NewVarName("item");
            context.AppendLine($"var {item} = default({NameOf(ItemOf(type))});");
            context.DeserializeContext.EmitDeserializeVar(item, ItemOf(type));
            context.AppendLine($"{context.Buffer}.Add({item});");
        });
    }

    public override string Argument(CSharpEmitRpcParameterContext context)
        => context.Buffer;

    public override string BufferType(ITypeSymbol type)
        => $"global::System.Collections.Generic.List<{NameOf(ItemOf(type))}>";

    private static ITypeSymbol ItemOf(ITypeSymbol type)
        => ((INamedTypeSymbol)type).TypeArguments[0];
}
