using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ReadyM.Api.Generators.Derive.CSharp.RpcParameters;

namespace ReadyM.Api.Generators;

/// <summary>
/// Runs on the Common project. For classes marked [RpcContracts], emits partial method
/// implementations and the ServerRpcManifest (the shared code assignment referenced by both the
/// server handler and client event generators). Overloads of a name collapse to one manifest entry
/// (one wire code). See <see cref="ClientToServerAttribute"/> for the direction rules.
/// </summary>
[Generator]
internal class ServerRpcContractGenerator : IIncrementalGenerator
{
    private const string ManifestClassName = "ServerRpcManifest";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var contractClasses = context.SyntaxProvider
            .CreateSyntaxProvider(Predicate, Transform)
            .Where(x => x is not null)
            .Collect();

        context.RegisterSourceOutput(contractClasses, GenerateSources);
    }

    private static bool Predicate(SyntaxNode node, CancellationToken _) =>
        node is ClassDeclarationSyntax cls && cls.AttributeLists.Count > 0;

    private static ContractClassInfo? Transform(GeneratorSyntaxContext context, CancellationToken _)
    {
        if (context.Node is not ClassDeclarationSyntax classSyntax)
            return null;

        if (context.SemanticModel.GetDeclaredSymbol(classSyntax) is not INamedTypeSymbol classSymbol)
            return null;

        if (!ServerRpcModel.HasContractsAttribute(classSymbol))
            return null;

        // Collect the partial void method stubs. Their names are the RPC event names.
        var declared = classSymbol.GetMembers().OfType<IMethodSymbol>().OrderBy(m => m.Name).ToLookup(IsStub);

        return new ContractClassInfo(classSymbol, [.. declared[true]], [.. declared[false].Where(ServerRpcModel.HasDirection)]);
    }

    private static bool IsStub(IMethodSymbol method) => method.IsPartialDefinition && method.ReturnsVoid && method.IsStatic;

    private static void GenerateSources(
        SourceProductionContext context,
        ImmutableArray<ContractClassInfo?> rawClasses)
    {
        // Every part of a class that has an attribute is found, and each says what the whole class is
        var classes = rawClasses.Where(c => c is not null).Select(c => c!)
            .GroupBy(c => c.Symbol, SymbolEqualityComparer.Default).Select(parts => parts.First())
            .ToList();
        if (classes.Count == 0)
            return;

        var allMethods = classes
            .SelectMany(c => c.Methods.Select(m => (Class: c, Method: m)))
            .ToList();

        foreach (var method in classes.SelectMany(c => c.NotStubs))
            context.ReportDiagnostic(Diagnostic.Create(
                new DiagnosticDescriptor(
                    "SRPC011", "RPC contract method is not a partial declaration",
                    "RPC contract method '{0}' must be declared 'static partial void' and without a body, or nothing is generated for it.",
                    "ServerRpc", DiagnosticSeverity.Error, true),
                method.Locations.FirstOrDefault(),
                method.Name));

        ValidateDirections(context, allMethods);

        // Two code spaces: what goes through the server, and what clients send each other. One
        // entry per unique name in each, sorted so every process assigns the same codes.
        var serverNames = Names(allMethods, ServerRpcModel.IsServerDirected);
        var clientNames = Names(allMethods, ServerRpcModel.IsClientToClients);

        // Manifest goes in the first contracts class's namespace (all should share a root namespace).
        var manifestNs = classes[0].Symbol.ContainingNamespace.ToDisplayString();

        // One manifest per assembly, so the assembly name is its stable identity. Offsets are
        // assigned in Id order at runtime, which keeps them independent of mod load order.
        var manifestId = classes[0].Symbol.ContainingAssembly.Name;

        foreach (var cls in classes)
            EmitPartialImplementations(context, cls);

        EmitManifest(context, manifestNs, manifestId, serverNames, clientNames);
    }

    private static List<string> Names(
        List<(ContractClassInfo Class, IMethodSymbol Method)> allMethods,
        System.Func<IMethodSymbol, bool> inSpace) =>
        allMethods
            .Where(x => inSpace(x.Method))
            .Select(x => x.Method.Name)
            .Distinct()
            .OrderBy(n => n, System.StringComparer.Ordinal)
            .ToList();

    /// <summary>
    /// Every method must declare at least one direction, and each direction of a name at most once.
    /// Violations are hard errors.
    /// </summary>
    private static void ValidateDirections(
        SourceProductionContext context,
        List<(ContractClassInfo Class, IMethodSymbol Method)> allMethods)
    {
        foreach (var (_, method) in allMethods)
        {
            if (!ServerRpcModel.IsServerDirected(method) && !ServerRpcModel.IsClientToClients(method))
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    new DiagnosticDescriptor(
                        "SRPC001", "Missing RPC direction",
                        "RPC contract method '{0}' must be marked [ClientToServer], [ServerToClient] "
                        + "and/or [ClientToClients].",
                        "ServerRpc", DiagnosticSeverity.Error, true),
                    method.Locations.FirstOrDefault(),
                    method.Name));

                continue;
            }

            if (ServerRpcModel.IsServerDirected(method) && ServerRpcModel.IsClientToClients(method))
                ReportMixedSpace(context, method);

            ValidateParameters(context, method);
        }

        foreach (var group in allMethods.GroupBy(x => x.Method.Name))
        {
            ReportIfDuplicateDirection(context, group, ServerRpcModel.IsClientToServer, "[ClientToServer]");
            ReportIfDuplicateDirection(context, group, ServerRpcModel.IsServerToClient, "[ServerToClient]");
            ReportIfDuplicateDirection(context, group, ServerRpcModel.IsClientToClients, "[ClientToClients]");

            // Overloads of a name share one wire code, and the two spaces number theirs separately,
            // so a name has to sit in one of them.
            if (group.Any(x => ServerRpcModel.IsServerDirected(x.Method))
                && group.Any(x => ServerRpcModel.IsClientToClients(x.Method)))
                foreach (var (_, method) in group)
                    ReportMixedSpace(context, method);
        }
    }

    /// <summary>A name is either relayed between clients or routed through the server, never both.</summary>
    private static void ReportMixedSpace(SourceProductionContext context, IMethodSymbol method)
        => context.ReportDiagnostic(Diagnostic.Create(
            new DiagnosticDescriptor(
                "SRPC006", "Mixed RPC directions",
                "RPC name '{0}' mixes [ClientToClients] with [ClientToServer] or [ServerToClient]. "
                + "A peer-to-peer RPC is assigned a client event code and cannot share a name with one "
                + "the server routes, so give it a name of its own.",
                "ServerRpc", DiagnosticSeverity.Error, true),
            method.Locations.FirstOrDefault(),
            method.Name));

    /// <summary>
    /// Whether every parameter can be sent. Checked here, where the contracts are, so both halves of a mod see the same error.
    /// </summary>
    private static void ValidateParameters(SourceProductionContext context, IMethodSymbol method)
    {
        foreach (var parameter in method.Parameters)
        {
            var location = parameter.Locations.FirstOrDefault() ?? method.Locations.FirstOrDefault();
            var isShape = RpcEntityParams.IsShape(parameter.Type, out var shape, out _);

            // A shape travels as its entity's network id, so one whose entities never get one cannot be sent
            if (isShape && !RpcEntityParams.CanBeOnTheNetwork(shape))
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    new DiagnosticDescriptor(
                        "SRPC008", "Entity parameter is never networked",
                        "Parameter '{0}' of '{1}' is {2}, which never has a network id: use a networked archetype or a "
                        + "replicated mixin.",
                        "ServerRpc", DiagnosticSeverity.Error, true),
                    location, parameter.Name, method.Name, shape.Name));
            }

            if (RpcParameterRules.ProblemOf(parameter.Type) is { } problem)
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    new DiagnosticDescriptor(
                        "SRPC009", "Parameter cannot be sent",
                        "Parameter '{0}' of '{1}': {2}.",
                        "ServerRpc", DiagnosticSeverity.Error, true),
                    location, parameter.Name, method.Name, problem));
            }

            if (!isShape && ShapeRpcParameterImpl.InvalidArgAttribute(parameter) is not null)
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    new DiagnosticDescriptor(
                        "SRPC010", "Not an entity parameter",
                        "Parameter '{0}' of '{1}' has [RpcInvalidArg], but only an archetype or a mixin can be invalid.",
                        "ServerRpc", DiagnosticSeverity.Error, true),
                    location, parameter.Name, method.Name));
            }
        }
    }

    private static void ReportIfDuplicateDirection(
        SourceProductionContext context,
        IEnumerable<(ContractClassInfo Class, IMethodSymbol Method)> group,
        System.Func<IMethodSymbol, bool> hasDirection,
        string directionLabel)
    {
        var matches = group.Where(x => hasDirection(x.Method)).ToList();
        if (matches.Count <= 1)
            return;

        foreach (var (_, method) in matches)
        {
            context.ReportDiagnostic(Diagnostic.Create(
                new DiagnosticDescriptor(
                    "SRPC002", "Duplicate RPC direction",
                    "RPC name '{0}' declares the {1} direction more than once.",
                    "ServerRpc", DiagnosticSeverity.Error, true),
                method.Locations.FirstOrDefault(),
                method.Name, directionLabel));
        }
    }

    private static void EmitPartialImplementations(
        SourceProductionContext context,
        ContractClassInfo cls)
    {
        var ns = cls.Symbol.ContainingNamespace.ToDisplayString();
        var className = cls.Symbol.Name;

        var sb = new StringBuilder();
        sb.AppendLine("""
// <auto-generated/>
""");

        // #error in the offending file for any undirected method (alongside the SRPC001 diagnostic).
        foreach (var method in cls.Methods)
        {
            if (!ServerRpcModel.IsServerDirected(method) && !ServerRpcModel.IsClientToClients(method))
            {
                sb.AppendLine($"""
#error RPC contract method '{method.Name}' must be marked [ClientToServer], [ServerToClient] and/or [ClientToClients].
""");
            }
        }

        sb.AppendLine($$"""
namespace {{ns}};

static partial class {{className}}
{
""");

        foreach (var method in cls.Methods)
        {
            var paramList = string.Join(", ", method.Parameters.Select(
                p => $"{p.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)} {p.Name}"));
            sb.AppendLine($$"""
    {{Keyword(method.DeclaredAccessibility)}} static partial void {{method.Name}}({{paramList}}) { }
""");
        }

        sb.AppendLine("""
}
""");

        context.AddSource(
            $"{cls.Symbol.ToDisplayString().Replace('.', '_')}_Contracts.g.cs",
            sb.ToString());
    }

    private static void EmitManifest(
        SourceProductionContext context,
        string ns,
        string manifestId,
        List<string> serverNames,
        List<string> clientNames)
    {
        var sb = new StringBuilder();
        sb.AppendLine($$"""
// <auto-generated/>
using ReadyM.Api.Multiplayer.Protocol;
using ReadyM.Api.Multiplayer.Protocol.Enums;

namespace {{ns}};

/// <exclude/>
/// <summary>
/// Single source of truth for server RPC code assignment in this mod.
/// Referenced by both the server handler and client event generators.
/// The host sets both offsets once at mod startup, before any InitRpc() runs, from the one code space.
/// </summary>
[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
public static class {{ManifestClassName}}
{
    /// <summary>
    /// Stable identity of this contract set (the declaring assembly's name). Offsets are
    /// assigned in Id order, so every process agrees regardless of mod load order.
    /// </summary>
    public const string Id = "{{manifestId}}";

    /// <summary>How many codes this set's server RPCs take.</summary>
    public const ushort TotalEventCount = {{serverNames.Count}};

    public static ushort Offset { get; set; }

    /// <summary>How many codes this set's client-to-clients RPCs take, numbered after every server-directed code.</summary>
    public const ushort TotalClientEventCount = {{clientNames.Count}};

    public static ushort ClientOffset { get; set; }

""");

        for (var i = 0; i < serverNames.Count; i++)
        {
            sb.AppendLine($"""
    public const RelayMessageCode {serverNames[i]}Code =
        (RelayMessageCode)(RelayMessageCode.MinAnyCustomEvent + {i});

""");
        }

        for (var i = 0; i < clientNames.Count; i++)
        {
            sb.AppendLine($"""
    public const RelayMessageCode {clientNames[i]}Code =
        (RelayMessageCode)(RelayMessageCode.MinAnyCustomEvent + {i});

""");
        }

        sb.AppendLine("""
}
""");

        context.AddSource($"{ManifestClassName}.g.cs", sb.ToString());
    }

    private sealed class ContractClassInfo(INamedTypeSymbol symbol, List<IMethodSymbol> methods, List<IMethodSymbol> notStubs)
    {
        public INamedTypeSymbol Symbol { get; } = symbol;
        public List<IMethodSymbol> Methods { get; } = methods;

        /// <summary>The methods that are given a direction and cannot be generated for.</summary>
        public List<IMethodSymbol> NotStubs { get; } = notStubs;
    }

    /// <summary>The keyword for a partial method's declared accessibility, which has to repeat on every part.</summary>
    private static string Keyword(Accessibility accessibility) => accessibility switch
    {
        Accessibility.Public => "public",
        Accessibility.Internal => "internal",
        Accessibility.Protected => "protected",
        Accessibility.ProtectedOrInternal => "protected internal",
        Accessibility.ProtectedAndInternal => "private protected",
        _ => "private"
    };
}
