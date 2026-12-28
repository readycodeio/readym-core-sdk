using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Archetypes;

/// <summary>Registers what a mixin adds to each archetype it extends, in the container a loader passes.</summary>
internal static class ExtendsEmitter
{
    public static void Emit(StringBuilder sb, DeclarationModel model)
    {
        // On an archetype it is an error (ShapeAttributeRules), so nothing is emitted for it
        if (model.Extends.Count == 0 || model.IsArchetype)
            return;

        sb.AppendLine($$"""

[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
internal static class {{model.Name}}Extends
{
    public static void Register({{ArchetypeNames.DependencyContainer}} services)
    {
""");

        foreach (var (archetype, _) in model.Extends)
        {
            var qualified = archetype.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

            sb.AppendLine($"""
        {ArchetypeNames.ArchetypeRegistrationHelper}.Extend<{qualified}, {model.QualifiedName}>(services);
""");
        }

        sb.AppendLine("""
    }
}
""");
    }
}
