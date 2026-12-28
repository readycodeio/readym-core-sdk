using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Archetypes;

/// <summary>Declares that a shape's component has to be given its memory before anything reads it.</summary>
internal static class NativeInitEmitter
{
    public static bool Applies(DeclarationModel model)
        => model.EmitsComponent && model.Accessors.Any(accessor => accessor.IsNativeContainer);

    public static void Emit(StringBuilder sb, DeclarationModel model)
    {
        if (!Applies(model))
            return;

        sb.AppendLine($$"""

[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
internal static class {{model.Name}}NativeInit
{
    public static void Register({{ArchetypeNames.DependencyContainer}} services)
        => {{ArchetypeNames.EntityHandlerRegistrationHelper}}.RegisterNativeInit<{{model.QualifiedComponent}}>(services);
}
""");
    }
}
