using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Archetypes;

/// <summary>
/// Registers what a shape asked to run as one of its entities is created.
/// </summary>
/// <remarks>
/// The registration sits inside the shape so it can call a handler the author kept private, which is
/// where a handler belongs: it is the shape's own startup, not an entry point for anyone else.
/// </remarks>
internal static class CreateHandlerEmitter
{
    public static readonly DiagnosticDescriptor NotAHandler = new(
        "READYM020",
        "Create handler cannot be run",
        "'{0}.{1}' is a create handler, so it has to be an instance method returning void. A handler "
        + "runs on the entity as it is created, and there is nobody to hand a result to.",
        "ReadyM",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor TooManyHandlers = new(
        "READYM021",
        "Shape declares more than one create handler",
        "'{0}' declares {1} create handlers, and the order between them would be nobody's to say. "
        + "Keep one and call the rest from it.",
        "ReadyM",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static ImmutableArray<Diagnostic> Check(DeclarationModel model)
    {
        if (model.CreateHandlers.Count == 0)
            return [];

        var at = model.Symbol.Locations.FirstOrDefault() ?? Location.None;

        if (model.CreateHandlers.Count > 1)
            return [Diagnostic.Create(TooManyHandlers, at, model.Name, model.CreateHandlers.Count)];

        var handler = model.CreateHandlers[0];

        return handler.IsStatic || !handler.ReturnsVoid
            ? [Diagnostic.Create(
                NotAHandler,
                handler.Locations.FirstOrDefault() ?? at,
                model.Name,
                handler.Name)]
            : [];
    }

    public static void Emit(SourceWriter writer, DeclarationModel model, Compilation compilation)
    {
        EmitWatchPoint(writer, model);

        if (Check(model).Length > 0 || model.CreateHandlers.Count == 0)
            return;

        var handler = model.CreateHandlers[0];

        EntityHandlerRegistrationEmitter.Emit(
            writer,
            compilation,
            $"{handler.Name}Registration",
            ArchetypeNames.CreateHandlerRegistration,
            $"{model.QualifiedAccessors}.Components",
            declaredByShape: true,
            Dependencies(handler),
            [$"new {model.QualifiedName}(handle).{handler.Name}({Arguments(handler)});"]);
    }

    /// <summary>
    /// The components a service watching this shape reacts to. The components a shape is made of never leave the
    /// assembly that declared it, and a service watching one may sit anywhere, so the shape hands them over from the
    /// inside.
    /// </summary>
    private static void EmitWatchPoint(SourceWriter writer, DeclarationModel model)
    {
        writer.Line();
        writer.Line("/// <exclude />");
        writer.Line("[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]");
        writer.Line($"public static {ArchetypeNames.ComponentSet} WatchedComponents => {model.QualifiedAccessors}.Components;");
    }

    /// <summary>What a shape's handler takes, which its registration's constructor takes in its place.</summary>
    internal static IReadOnlyList<(string Type, string Name)> Dependencies(IMethodSymbol handler)
        => handler.Parameters
            .Select(parameter => (parameter.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), parameter.Name))
            .ToList();

    internal static string Arguments(IMethodSymbol handler)
        => string.Join(", ", handler.Parameters.Select(parameter => "_" + parameter.Name));
}
