using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Archetypes;

/// <summary>
/// Registers the components a shape brings on the "all" twin: the one the generator emits for it, an archetype's
/// marker, and a borrowed one declared in the same assembly that is not networked. Each is brought by exactly one
/// shape, so each is registered once.
/// </summary>
internal static class ComponentRegistrationEmitter
{
    public static string NameOf(INamedTypeSymbol symbol) => symbol.Name + "ComponentRegistrationHelper";

    public static bool Applies(DeclarationModel model) => Components(model).Any();

    public static void Emit(StringBuilder sb, DeclarationModel model)
    {
        if (!Applies(model))
            return;

        sb.AppendLine($$"""

[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
internal static class {{NameOf(model.Symbol)}}
{
    public static void Register({{ArchetypeNames.DependencyContainer}} services)
    {
""");

        foreach (var component in Components(model))
            sb.AppendLine($"""
        {ArchetypeNames.ComponentRegistrationHelper}.Register<{component}>(services);
""");

        sb.AppendLine("""
    }
}
""");
    }

    private static IEnumerable<string> Components(DeclarationModel model)
    {
        if (model.EmitsComponent)
            yield return model.QualifiedComponent;
        else if (model.ExplicitComponent is { } borrowed
                 && SymbolEqualityComparer.Default.Equals(borrowed.ContainingAssembly, model.Symbol.ContainingAssembly)
                 && !borrowed.AllInterfaces.Any(contract => "global::" + contract.ToDisplayString() == ArchetypeNames.NetworkedComponent))
            yield return model.QualifiedComponent;

        if (model.NeedsMarker)
            yield return model.QualifiedMarker;
    }
}
