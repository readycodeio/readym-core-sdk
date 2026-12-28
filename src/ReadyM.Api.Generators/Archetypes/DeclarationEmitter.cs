using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Archetypes;

/// <summary>Registers the archetype's one declaration, its components and its tags, in the container a loader passes.</summary>
internal static class DeclarationEmitter
{
    public static void Emit(StringBuilder sb, DeclarationModel model)
    {
        // typeof rather than a name, so the compiler is the one that says a tag is misspelt or is not visible from here
        var tags = string.Concat(
            model.Tags.Select(tag => $", typeof({tag.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)})"));

        sb.AppendLine($$"""

[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
internal static class {{model.Name}}Declared
{
    public static void Register({{ArchetypeNames.DependencyContainer}} services)
        => {{ArchetypeNames.ArchetypeRegistrationHelper}}.Declare<{{model.QualifiedName}}>(services{{tags}});
}
""");
    }
}
