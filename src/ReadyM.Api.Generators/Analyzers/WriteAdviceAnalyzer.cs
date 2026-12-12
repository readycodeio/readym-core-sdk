using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using ReadyM.Api.Generators.Archetypes;

namespace ReadyM.Api.Generators.Analyzers;

/// <summary>Warns on a server write to a property its archetype marks with [WriteAdvice].</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WriteAdviceAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor Rule = new(
        "READYM054",
        "Property is written directly against its archetype's advice",
        "'{0}.{1}' is written directly - {2}",
        "ReadyM",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "The archetype marks the property with [WriteAdvice]: writing it works, but something else "
            + "does the job better, and the advice names it.");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Rule];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(Start);
    }

    private static void Start(CompilationStartAnalysisContext context)
    {
        // A client already gets READYM017
        if (SdkRuntime.RestrictsWrites(SdkRuntime.Of(context.Compilation, context.Options.AnalyzerConfigOptionsProvider)))
            return;

        var advice = new ConcurrentDictionary<INamedTypeSymbol, ImmutableDictionary<string, string>>(SymbolEqualityComparer.Default);

        context.RegisterOperationAction(
            operation => Inspect(operation, advice),
            OperationKind.SimpleAssignment,
            OperationKind.CompoundAssignment,
            OperationKind.CoalesceAssignment,
            OperationKind.Increment,
            OperationKind.Decrement);
    }

    private static void Inspect(
        OperationAnalysisContext context,
        ConcurrentDictionary<INamedTypeSymbol, ImmutableDictionary<string, string>> advice)
    {
        var target = context.Operation switch
        {
            IAssignmentOperation assignment => assignment.Target,
            IIncrementOrDecrementOperation step => step.Target,
            _ => null
        };

        if (target is not IPropertyReferenceOperation { Property: { SetMethod: not null } property }
            || property.ContainingType is not { } shape
            || !advice.GetOrAdd(shape, AdviceOf).TryGetValue(property.Name, out var text)
            || CreateHandlers.Encloses(context.ContainingSymbol))
            return;

        context.ReportDiagnostic(Diagnostic.Create(Rule, target.Syntax.GetLocation(), shape.Name, property.Name, text));
    }

    private static ImmutableDictionary<string, string> AdviceOf(INamedTypeSymbol shape)
    {
        var found = ImmutableDictionary.CreateBuilder<string, string>();
        foreach (var attribute in shape.GetAttributes())
        {
            var arguments = attribute.ConstructorArguments;
            if (attribute.AttributeClass?.Name == "WriteAdviceAttribute"
                && arguments.Length == 2
                && arguments[0].Value is string property
                && arguments[1].Value is string text)
                found[property] = text;
        }

        return found.ToImmutable();
    }
}
