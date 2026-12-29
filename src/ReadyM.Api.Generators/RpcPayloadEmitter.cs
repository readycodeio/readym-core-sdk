using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using ReadyM.Api.Generators.Derive.CSharp;
using ReadyM.Api.Generators.Derive.CSharp.RpcParameters;

namespace ReadyM.Api.Generators;

/// <summary>
/// The payload of an RPC, which both sides write and read the same way, as <see cref="RpcRegistrationEmitter"/> does the
/// registration. What one parameter needs is decided by its <see cref="ICSharpRpcParameterImpl"/>.
/// </summary>
internal static class RpcPayloadEmitter
{
    public static string ParameterList(IMethodSymbol method)
        => string.Join(", ", method.Parameters.Select(p => $"{p.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)} {p.Name}"));

    public static void EmitWrite(StringBuilder sb, IMethodSymbol method, RpcSide side)
    {
        foreach (var (impl, context) in Parameters(sb, method, side, "        "))
            impl.EmitWrite(context.Parameter.Type, context);
    }

    /// <summary>
    /// Reads the parameters, and leaves the handler out when the message is broken or an argument may not be passed. An argument
    /// is only judged once the whole message was read.
    /// </summary>
    /// <param name="from">Who sent it, as a log template, with the argument that fills it.</param>
    public static void EmitRead(
        StringBuilder sb, IMethodSymbol method, RpcSide side, string indent, string mod, (string Template, string Argument) from)
    {
        if (method.Parameters.Length == 0)
            return;

        var parameters = Parameters(sb, method, side, indent);

        sb.AppendLine($"""
{indent}var __ok = true;
""");

        foreach (var (impl, context) in parameters)
            impl.EmitRead(context.Parameter.Type, context);

        sb.AppendLine($$"""
{{indent}}if (!__ok)
{{indent}}{
{{indent}}    global::Microsoft.Extensions.Logging.LoggerExtensions.LogError(base.Logger, "Dropped {Rpc} from {{from.Template}} for {Handler} of mod '{Mod}': the message is cut short or broken", "{{method.Name}}"{{from.Argument}}, "{{side.ClassName}}.On{{method.Name}}", "{{mod}}");
{{indent}}    {{side.Leave}}
{{indent}}}
""");

        foreach (var (impl, context) in parameters)
            impl.EmitCheck(context.Parameter.Type, context);
    }

    /// <summary>What the handler is called with, in the contract's order.</summary>
    public static IEnumerable<string> Arguments(IMethodSymbol method, RpcSide side)
        => Parameters(new StringBuilder(), method, side, string.Empty).Select(p => p.Impl.Argument(p.Context));

    public static void EmitBuffers(StringBuilder sb, IMethodSymbol method, RpcSide side)
    {
        foreach (var (impl, context) in Parameters(sb, method, side, "    "))
        {
            if (impl.BufferType(context.Parameter.Type) is { } type)
                context.AppendLine($"private {type} {context.Buffer};");
        }
    }

    public static void EmitDisposeBuffers(StringBuilder sb, IMethodSymbol method, RpcSide side)
    {
        foreach (var (impl, context) in Parameters(sb, method, side, "        "))
            impl.EmitDisposeBuffer(context.Parameter.Type, context);
    }

    private static List<(ICSharpRpcParameterImpl Impl, CSharpEmitRpcParameterContext Context)> Parameters(
        StringBuilder sb, IMethodSymbol method, RpcSide side, string indent)
    {
        var state = new CSharpEmitState(sb, new CSharpMethodState(new CSharpClassState(new CSharpModuleState()), "__"));
        state.ResetIndent(indent);

        return
        [
            .. method.Parameters.Select(parameter => (
                CSharpFieldSupportRegistry.RpcParameterVisitor.GetImpl(parameter.Type, true),
                new CSharpEmitRpcParameterContext(state, parameter, method.Name, side)))
        ];
    }
}
