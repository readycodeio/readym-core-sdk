using System.Linq;
using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Archetypes;

/// <summary>Declares that a shape's component has to be given its memory before anything reads it.</summary>
internal static class NativeInitEmitter
{
    public static bool Applies(DeclarationModel model)
        => model.EmitsComponent && model.Accessors.Any(accessor => accessor.IsNativeContainer);

    public static void Emit(SourceWriter writer, DeclarationModel model)
    {
        if (!Applies(model))
            return;

        writer.Line();
        writer.Line("[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]");

        using (writer.Braces($"internal static class {model.Name}NativeInit"))
        {
            writer.Line($"public static void Register({ArchetypeNames.DependencyContainer} services)");
            writer.Line($"    => {ArchetypeNames.EntityHandlerRegistrationHelper}.RegisterNativeInit<{model.QualifiedComponent}>(services);");
        }
    }
}
