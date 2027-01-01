using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators;

[SuppressMessage("MicrosoftCodeAnalysisCorrectness", "RS1035")]
internal static class DeriveCppFileUtils
{
    /// <summary>
    /// Keeps each header in the compilation, as a comment, and writes it to GeneratedCppPath in a project that sets GeneratedCppEnabled.
    /// </summary>
    public static void RegisterHeaders(
        IncrementalGeneratorInitializationContext context,
        IncrementalValuesProvider<(string Name, string Code)> headers)
    {
        var outputPathProvider =
            context.AnalyzerConfigOptionsProvider
                .Select((options, _) =>
                {
                    var genCppPath = options.GlobalOptions.TryGetValue(
                        "build_property.GeneratedCppPath",
                        out var path)
                        ? path
                        : null;
                    var genCppEnabled = options.GlobalOptions.TryGetValue(
                        "build_property.GeneratedCppEnabled",
                        out var enabled) && enabled == "true";
                    (string? GenCppPath, bool GenCppEnabled) opts = (genCppPath, genCppEnabled);
                    return opts;
                });
        var combined = headers.Combine(outputPathProvider);

        context.RegisterSourceOutput(
            combined,
            (spc, result) =>
            {
                // NOTE: For debugging purposes
                var source = result.Left.Code;
                // Replace /* with (* and */ with *)
                source = System.Text.RegularExpressions.Regex.Replace(source, @"/\*", "(*");
                source = System.Text.RegularExpressions.Regex.Replace(source, @"\*/", "*)");

                spc.AddSource(result.Left.Name + ".g.h", $"""
/*
{source}
*/
""");

                if (!result.Right.GenCppEnabled)
                    return;

                if (result.Right.GenCppPath == null)
                {
                    spc.ReportDiagnostic(Diagnostic.Create(
                        new DiagnosticDescriptor(
                            id: "CPP002",
                            title: "Cpp generator output path",
                            messageFormat: "Cpp generator output path is empty",
                            category: "Generator",
                            defaultSeverity: DiagnosticSeverity.Error,
                            isEnabledByDefault: true),
                        Location.None));

                    return;
                }

                var cppGenPath = Path.GetFullPath(result.Right.GenCppPath);
                var fileName = result.Left.Name + ".g.h";
                var fullFileName = Path.Combine(cppGenPath, fileName);

                spc.ReportDiagnostic(Diagnostic.Create(
                    new DiagnosticDescriptor(
                        id: "CPP001",
                        title: "Cpp generator output",
                        messageFormat: "Generated file = '{0}'",
                        category: "Generator",
                        defaultSeverity: DiagnosticSeverity.Info,
                        isEnabledByDefault: true),
                    Location.None,
                    fullFileName));

                Directory.CreateDirectory(cppGenPath);

                if (!File.Exists(fullFileName) || !string.Equals(File.ReadAllText(fullFileName), result.Left.Code, StringComparison.Ordinal))
                {
                    File.WriteAllText(fullFileName, result.Left.Code);
                }
            });
    }
}
