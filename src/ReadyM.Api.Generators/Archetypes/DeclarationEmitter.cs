using System.Linq;
using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Archetypes;

/// <summary>Registers the archetype's one declaration, its components and its tags, in the container a loader passes.</summary>
internal static class DeclarationEmitter
{
    public static void Emit(SourceWriter writer, DeclarationModel model)
    {
        writer.Line();
        writer.Line("[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]");

        // typeof rather than a name, so the compiler is the one that says a tag is misspelt or is not visible from here
        var tags = string.Concat(
            model.Tags.Select(tag => $", typeof({tag.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)})"));

        using (writer.Braces($"internal static class {model.Name}Declared"))
        {
            writer.Line($"public static void Register({ArchetypeNames.DependencyContainer} services)");
            writer.Line($"    => {ArchetypeNames.ArchetypeRegistrationHelper}.Declare<{model.QualifiedName}>(services{tags});");
        }
    }
}
