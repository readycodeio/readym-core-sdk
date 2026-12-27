using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Derive.CSharp.Serialization.Common;

/// <summary>A reference to another entity, which a component stores as a RawEntity.</summary>
internal sealed class EntityReferenceSerializationImpl : SerializableTypeSerializationImplBase
{
    public override bool Supports(ITypeSymbol type)
        => SerializationHelper.IsRawEntity(type);
}
