using System.Linq;
using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Archetypes;

/// <summary>Registers what a mixin adds to each archetype it extends, in the container a loader passes.</summary>
internal static class ExtendsEmitter
{
    public static void Emit(SourceWriter writer, DeclarationModel model)
    {
        // On an archetype it is an error (ShapeAttributeRules), so nothing is emitted for it
        if (model.Extends.Count == 0 || model.IsArchetype)
            return;

        writer.Line();
        writer.Line("[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]");

        using (writer.Braces($"internal static class {model.Name}Extends"))
        using (writer.Braces($"public static void Register({ArchetypeNames.DependencyContainer} services)"))
        {
            foreach (var (archetype, _) in model.Extends)
            {
                var qualified = archetype.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

                writer.Line($"{ArchetypeNames.ArchetypeRegistrationHelper}.Extend<{qualified}, {model.QualifiedName}>(services);");
            }
        }
    }
}
