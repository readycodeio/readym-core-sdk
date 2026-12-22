using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace ReadyM.Abi.Generators;

/// <summary>A Lua file's contracts as export models, read by the parser the relay uses, so both agree on every id.</summary>
internal static class LuaContracts
{
    public static ImmutableArray<SdkExportGenerator.BuildResult> Build(AdditionalText file, CancellationToken ct)
    {
        var text = file.GetText(ct);
        if (text is null)
            return [];

        var set = LuaContractParser.Parse(text.ToString());
        var name = System.IO.Path.GetFileName(file.Path);
        var results = new List<SdkExportGenerator.BuildResult>();

        foreach (var error in set.Errors)
            results.Add(new SdkExportGenerator.BuildResult(null, [Diagnostic.Create(SdkExportGenerator.LuaContract, At(file, text, error.Line), $"{name}:{error.Line}: {error.Message}")]));

        foreach (var contract in set.Contracts)
        {
            var methods = contract.Methods.Select(m => new ExportMethod(
                m.Name, m.LuaName, m.Fn, $"{contract.Interface}_{m.Name}",
                new EquatableArray<ExportParam>([.. m.Params.Select(p => new ExportParam(p.Name, KindOf(p.Kind), new EquatableArray<ExportType>([])))]),
                KindOf(m.Ret),
                new EquatableArray<string>([.. m.Doc]))).ToArray();
            var model = new ExportModel(
                contract.Namespace, contract.Interface, $"{contract.Namespace}.{contract.Interface}", contract.Module,
                Names.Camel(contract.Interface), new EquatableArray<ExportMethod>(methods), $"{contract.Name} in {name}");
            results.Add(new SdkExportGenerator.BuildResult(model, []));
        }

        return [.. results];
    }

    private static Kind KindOf(string kind) => kind switch
    {
        "bool" => Kind.Bool,
        "i32" => Kind.I32,
        "u32" => Kind.U32,
        "i64" => Kind.I64,
        "f64" => Kind.F64,
        "str" => Kind.Str,
        _ => Kind.Void,
    };

    private static Location At(AdditionalText file, SourceText text, int line)
    {
        var span = text.Lines[System.Math.Max(0, System.Math.Min(line, text.Lines.Count) - 1)];
        return Location.Create(file.Path, span.Span, new LinePositionSpan(new LinePosition(span.LineNumber, 0), new LinePosition(span.LineNumber, span.Span.Length)));
    }
}
