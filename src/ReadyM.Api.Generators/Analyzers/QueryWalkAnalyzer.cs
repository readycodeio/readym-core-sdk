using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using ReadyM.Api.Generators.Archetypes;

namespace ReadyM.Api.Generators.Analyzers;

/// <summary>
/// Turns "foreach statement cannot operate on variables of type EntityQuery&lt;T&gt;" into why there is no walk by view,
/// and what to write instead. It reports beside the compiler's error, at the same place.
/// </summary>
/// <remarks>
/// A plain foreach over a query always walks it by view, and binds only a <c>GetEnumerator</c> that is generated: the
/// side member of a single shape (see <see cref="SideMemberEmitter"/>), or the walk of a combination the project
/// queries (see <c>ChunkCombinationGenerator</c>). There is no walk by entity for it to bind instead; that one is
/// asked for by name, with <c>.Entities()</c>. So where nothing is generated the loop does not compile, and this says
/// which of the reasons it is.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class QueryWalkAnalyzer : DiagnosticAnalyzer
{
    private const string ClientNamespace = "ReadyM.SDK.Client.Entities";

    private const string ServerNamespace = "ReadyM.SDK.Server.Entities";

    private const string Entities = "write '.Entities()' to walk it by entity";

    private static readonly DiagnosticDescriptor Rule = new(
        "READYM063",
        "A plain foreach over a query has no walk by view",
        "{0}",
        "ReadyM",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "A plain foreach over a query walks it by view, through a GetEnumerator generated for the shape on "
            + "the project's side, and never yields the shape itself. Where none is generated the loop does not compile. "
            + "The message says why, and what to write: '.Entities()' walks any query by entity.");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Rule];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(Start);
    }

    private static void Start(CompilationStartAnalysisContext context)
    {
        var kind = SdkRuntime.Of(context.Compilation, context.Options.AnalyzerConfigOptionsProvider);
        var views = ChunkNames.TargetCarriesViews(context.Compilation);

        context.RegisterSyntaxNodeAction(
            node => Inspect(node, kind, views),
            SyntaxKind.ForEachStatement,
            SyntaxKind.ForEachVariableStatement);
    }

    private static void Inspect(SyntaxNodeAnalysisContext context, SdkSupportKind kind, bool views)
    {
        var loop = (CommonForEachStatementSyntax)context.Node;
        var model = context.SemanticModel;

        // Only a loop the compiler found no GetEnumerator for.
        if (model.GetForEachStatementInfo(loop).GetEnumeratorMethod is not null)
            return;

        // A deconstructing loop that binds nothing leaves the expression's own type unknown, and keeps the query's as
        // the type it is converted to.
        var types = model.GetTypeInfo(loop.Expression, context.CancellationToken);

        if ((Query(types.Type) ?? Query(types.ConvertedType)) is not { } query)
            return;

        var side = query.ContainingNamespace.ToDisplayString();

        var client = side == ClientNamespace;

        if (Why(context.Compilation, kind, views, query, client) is { } message)
            context.ReportDiagnostic(Diagnostic.Create(Rule, loop.Expression.GetLocation(), message));
    }

    /// <summary>The type, when it is one half's query or scoped query.</summary>
    private static INamedTypeSymbol? Query(ITypeSymbol? type)
        => type is INamedTypeSymbol { Name: "EntityQuery" or "ScopedQuery" } query
           && query.ContainingNamespace?.ToDisplayString() is ClientNamespace or ServerNamespace
            ? query
            : null;

    private static string? Why(Compilation compilation, SdkSupportKind kind, bool views, INamedTypeSymbol query, bool client)
    {
        var sideName = client ? "client" : "server";

        if (query.Name == "ScopedQuery")
            return $"A scoped query has no walk by view, as a scope's entities lie scattered over the chunks: {Entities}";

        if (!views)
            return "This target has no views (it is older than net9.0, such as netstandard2.0), so a query has no walk by "
                + $"view: {Entities}";

        foreach (var argument in query.TypeArguments)
        {
            if (argument is not INamedTypeSymbol shape || !SideMembersGenerator.IsShape(shape))
                return $"'{argument.Name}' has no view, so the query has no walk by view: {Entities}, or name the shape";

            if (!SymbolEqualityComparer.Default.Equals(shape.ContainingAssembly, compilation.Assembly)
                && !SideMembersGenerator.HasView(shape))
                return $"'{shape.Name}' has no view, as {shape.ContainingAssembly.Name} was built for a target without "
                    + $"views: {Entities}";
        }

        if (query.TypeArguments.Length > 1)
            return Several(kind, query, client, sideName);

        var single = (INamedTypeSymbol)query.TypeArguments[0];
        var walk = $"The walk by view of '{single.Name}' on the {sideName}";
        var declaring = single.ContainingAssembly;
        var setting = SideCompanions.SettingOf(client);

        return SideCompanions.ReachOf(compilation, kind, declaring, client) switch
        {
            (SideCompanions.Reach.NoSide, _) => $"{walk} is generated in a project for the {sideName}, and this project "
                + $"has no {sideName} side (SdkRuntime is '{kind}'): {Entities}",
            (SideCompanions.Reach.Off, _) => $"{walk} is generated by a {sideName} companion, and {declaring.Name} has "
                + $"none ({setting} is None): {Entities}",
            (SideCompanions.Reach.NotNamed, _) => $"{walk} is generated by a {sideName} companion, and {declaring.Name} "
                + $"names none: set {setting} in {declaring.Name}",
            (SideCompanions.Reach.NotReferenced, var companion) => $"{walk} is generated by {companion}, the {sideName} "
                + $"companion of {declaring.Name}: reference {companion}",
            _ => null,
        };
    }

    /// <summary>A combination's walk is generated where the project queries it, for the sides the project has.</summary>
    private static string Several(SdkSupportKind kind, INamedTypeSymbol query, bool client, string sideName)
    {
        if (!(client ? SdkRuntime.HasClient(kind) : SdkRuntime.HasServer(kind)))
            return $"A query over several shapes is walked by view in a project for the {sideName}, and this project has "
                + $"no {sideName} side (SdkRuntime is '{kind}'): {Entities}";

        var shapes = string.Join(", ", query.TypeArguments.Select(argument => argument.Name));

        return $"A query over several shapes is walked by view through a walk generated where '.Query<{shapes}>()' is "
            + $"written in this project, and it is not: loop over '.Query<{shapes}>()' itself, or {Entities}";
    }
}
