using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Archetypes;

/// <summary>
/// Registers what a shape asked to run just before one of its entities goes.
/// </summary>
/// <remarks>
/// The registration sits inside the shape so it can call a handler the author kept private, which is
/// where a handler belongs: it is the shape's own teardown, not an entry point for anyone else.
/// </remarks>
internal static class DeleteHandlerEmitter
{
    public static readonly DiagnosticDescriptor NotAHandler = new(
        "READYM028",
        "Delete handler cannot be run",
        "'{0}.{1}' is a delete handler, so it has to be an instance method returning void. A handler "
        + "runs on the entity as it goes, and there is nobody left to hand a result to.",
        "ReadyM",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor TooManyHandlers = new(
        "READYM029",
        "Shape declares more than one delete handler",
        "'{0}' declares {1} delete handlers, and the order between them would be nobody's to say. "
        + "Keep one and call the rest from it.",
        "ReadyM",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static ImmutableArray<Diagnostic> Check(DeclarationModel model)
    {
        if (model.DeleteHandlers.Count == 0)
            return [];

        var at = model.Symbol.Locations.FirstOrDefault() ?? Location.None;

        if (model.DeleteHandlers.Count > 1)
            return [Diagnostic.Create(TooManyHandlers, at, model.Name, model.DeleteHandlers.Count)];

        var handler = model.DeleteHandlers[0];

        return handler.IsStatic || !handler.ReturnsVoid
            ? [Diagnostic.Create(
                NotAHandler,
                handler.Locations.FirstOrDefault() ?? at,
                model.Name,
                handler.Name)]
            : [];
    }

    public static void Emit(StringBuilder sb, DeclarationModel model, Compilation compilation)
    {
        if (Check(model).Length > 0 || model.DeleteHandlers.Count == 0)
            return;

        var handler = model.DeleteHandlers[0];

        var run = $"""
            new {model.QualifiedName}(handle).{handler.Name}({CreateHandlerEmitter.Arguments(handler)});
""";

        EntityHandlerRegistrationEmitter.Emit(
            sb,
            compilation,
            $"{handler.Name}DeleteRegistration",
            ArchetypeNames.DeleteHandlerRegistration,
            $"{model.QualifiedAccessors}.Components",
            declaredByShape: true,
            CreateHandlerEmitter.Dependencies(handler),
            run);
    }
}
