using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Derive.CSharp.Serialization;

/// <summary>
/// What kind of type a value is, and what it is made of: <c>Supports</c> recognizes the type, and visiting tells the context's
/// codec to write it, item by item for a collection. It never holds a line that writes or reads, nor the name of a format's
/// method, because every side shares the common impls. The interface is empty on purpose: a question only one side asks is
/// answered by which list an impl is in.
/// </summary>
internal interface ICSharpTypeSerializationImpl
    : IDeriveSupportImpl<ITypeSymbol, CSharpEmitSerializeContext>,
      IDeriveSupportImpl<ITypeSymbol, CSharpEmitDeserializeContext>
{
}