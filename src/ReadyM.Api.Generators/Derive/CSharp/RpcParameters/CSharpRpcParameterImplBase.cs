using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Derive.CSharp.RpcParameters;

internal abstract class CSharpRpcParameterImplBase : ICSharpRpcParameterImpl
{
    public abstract bool Supports(ITypeSymbol type);

    public abstract IEnumerable<ITypeSymbol> Values(ITypeSymbol type);

    public abstract void EmitWrite(ITypeSymbol type, CSharpEmitRpcParameterContext context);

    public abstract void EmitRead(ITypeSymbol type, CSharpEmitRpcParameterContext context);

    public virtual void EmitCheck(ITypeSymbol type, CSharpEmitRpcParameterContext context)
    {
    }

    public virtual string Argument(CSharpEmitRpcParameterContext context)
        => context.Name;

    public virtual string? BufferType(ITypeSymbol type)
        => null;

    public virtual void EmitDisposeBuffer(ITypeSymbol type, CSharpEmitRpcParameterContext context)
    {
    }

    protected static string NameOf(ITypeSymbol type)
        => type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
}
