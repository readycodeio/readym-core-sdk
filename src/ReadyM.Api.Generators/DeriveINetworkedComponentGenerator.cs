using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ReadyM.Api.Generators.Archetypes;

namespace ReadyM.Api.Generators;

[Generator]
[SuppressMessage("MicrosoftCodeAnalysisDesign", "RS1032:Define diagnostic message correctly")]
internal sealed class DeriveINetworkedComponentGenerator : IIncrementalGenerator
{
    private struct TransformResult(string hintName, string code, Exception? exception)
    {
        public string HintName { get; } = hintName;
        public string Code { get; } = code;
        public Exception? Exception { get; } = exception;

        public static TransformResult Success(string hintName, string code)
            => new(hintName, code, null);
        public static TransformResult FatalError(Exception exception)
            => new(string.Empty, string.Empty, exception);
    }

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var codeProvider = context.SyntaxProvider.ForAttributeWithMetadataName(
            "ReadyM.Api.Multiplayer.Generators.DeriveINetworkedComponentAttribute",
            static (node, _) => node is TypeDeclarationSyntax,
            Transform);

        context.RegisterSourceOutput(
            codeProvider,
            (spc, result) =>
            {
                if (result.Exception is not null)
                {
                    spc.ReportDiagnostic(Diagnostic.Create(
                        new DiagnosticDescriptor(
                            id: "DNC001",
                            title: $"{nameof(DeriveINetworkedComponentGenerator)} generator failed",
                            messageFormat: "Source generator failed: {0}",
                            category: "Generator",
                            defaultSeverity: DiagnosticSeverity.Error,
                            isEnabledByDefault: true),
                        Location.None,
                        string.Join("\\n", result.Exception.ToString().Split(["\r\n", "\r", "\n"], StringSplitOptions.None))));

                    return;
                }

                spc.AddSource(result.HintName, result.Code);
            });
    }

    private static TransformResult Transform(GeneratorAttributeSyntaxContext context, CancellationToken ct)
    {
        try
        {
            var symbol = (INamedTypeSymbol)context.TargetSymbol;
            var targetModel = DeriveComponentUtils.GetTargetModel(symbol, context.SemanticModel.Compilation);

            return TransformResult.Success(
                ArchetypeNames.HintOf(symbol, "NetworkedComponent"), ReplicatedComponentEmitter.Emit(targetModel));
        }
        catch (Exception ex)
        {
            return TransformResult.FatalError(ex);
        }
    }
}
