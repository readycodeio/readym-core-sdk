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

    /// A target without one leaves Register for the host to call when it loads the mod.
    /// <summary>
    /// Present is not enough: a netstandard2.0 target has no such attribute of its own, and a
    /// polyfill one of its references declares is internal to that assembly, so naming it here
    /// would not compile.
    /// </summary>
    private static bool Accessible(Compilation compilation, string metadataName)
    {
        var type = compilation.GetTypeByMetadataName(metadataName);

        return type is not null && compilation.IsSymbolAccessibleWithin(type, compilation.Assembly);
    }

    internal static bool HasModuleInitializer(Compilation compilation)
        => Accessible(compilation, "System.Runtime.CompilerServices.ModuleInitializerAttribute");
}
