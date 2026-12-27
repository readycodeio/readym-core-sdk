using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Derive.CSharp.Serialization;

internal class CSharpEmitDeserializeContext(
    CSharpEmitState state,
    IDeriveSupportVisitor<ITypeSymbol, CSharpEmitDeserializeContext> visitor,
    ICSharpSerializationCodec codec,
    string field) : CSharpEmitContextBase(state)
{
    public readonly ICSharpSerializationCodec Codec = codec;

    /// <summary>The component and field the value belongs to, for errors.</summary>
    public readonly string Field = field;

    public void EmitDeserializeVar(string varName, ITypeSymbol varType)
    {
        using (State.WithCurrent(varName, varType))
        {
            visitor.Visit(varType, this);
        }
    }
}
