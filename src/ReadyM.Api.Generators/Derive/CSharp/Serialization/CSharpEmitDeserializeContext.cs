using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Derive.CSharp.Serialization;

internal class CSharpEmitDeserializeContext(
    CSharpEmitState state,
    IDeriveSupportVisitor<ITypeSymbol, CSharpEmitDeserializeContext> visitor,
    ICSharpSerializationEmitter emitter) : CSharpEmitContextBase(state)
{
    public readonly ICSharpSerializationEmitter Emitter = emitter;

    public void EmitDeserializeVar(string varName, ITypeSymbol varType)
    {
        using (State.WithCurrent(varName, varType))
        {
            visitor.Visit(varType, this);
        }
    }
}
