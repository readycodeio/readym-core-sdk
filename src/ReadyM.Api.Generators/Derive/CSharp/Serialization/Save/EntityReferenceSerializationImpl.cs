using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Derive.CSharp.Serialization.Save;

/// <summary>Saves only: a reference to another entity. The network has no meaning for a local entity.</summary>
internal sealed class EntityReferenceSerializationImpl : SerializableTypeSerializationImplBase
{
    public override bool Supports(ITypeSymbol type)
        => type.Name == "Entity" && type.ContainingNamespace?.ToDisplayString() == "Friflo.Engine.ECS";
}
