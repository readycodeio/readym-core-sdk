using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Derive.CSharp.RpcParameters;

/// <summary>One value. Also the fallback, for which the type serialization emits the build error.</summary>
internal sealed class ValueRpcParameterImpl : CSharpRpcParameterImplBase
{
    public override bool Supports(ITypeSymbol type)
        => CSharpFieldSupportRegistry.NetworkValueSerializeVisitor.TryGetImpl(type, false, out _);

    public override IEnumerable<ITypeSymbol> Values(ITypeSymbol type)
        => [type];

    public override void EmitWrite(ITypeSymbol type, CSharpEmitRpcParameterContext context)
        => context.SerializeContext.EmitSerializeVar(context.Name, type);

    public override void EmitRead(ITypeSymbol type, CSharpEmitRpcParameterContext context)
    {
        context.AppendLine($"{NameOf(type)} {context.Name} = default;");
        context.DeserializeContext.EmitDeserializeVar(context.Name, type);
    }
}
