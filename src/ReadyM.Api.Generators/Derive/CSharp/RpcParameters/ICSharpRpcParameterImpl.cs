using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Derive.CSharp.RpcParameters;

/// <summary>
/// How an RPC sends one kind of parameter and hands it to the handler. The values it is made of go to the type serialization, as
/// a component's do.
/// </summary>
internal interface ICSharpRpcParameterImpl : IDeriveSupportImplBase<ITypeSymbol>
{
    /// <summary>What the parameter is made of, each of which the type serialization has to support.</summary>
    IEnumerable<ITypeSymbol> Values(ITypeSymbol type);

    void EmitWrite(ITypeSymbol type, CSharpEmitRpcParameterContext context);

    void EmitRead(ITypeSymbol type, CSharpEmitRpcParameterContext context);

    /// <summary>Leaves the handler out for an argument that was read but may not be passed.</summary>
    void EmitCheck(ITypeSymbol type, CSharpEmitRpcParameterContext context);

    /// <summary>What the handler is called with.</summary>
    string Argument(CSharpEmitRpcParameterContext context);

    /// <summary>The type of the field that is filled again by every message, or null when there is none.</summary>
    string? BufferType(ITypeSymbol type);

    void EmitDisposeBuffer(ITypeSymbol type, CSharpEmitRpcParameterContext context);
}
