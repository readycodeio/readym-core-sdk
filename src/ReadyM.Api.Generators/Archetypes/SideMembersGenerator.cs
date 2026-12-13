using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ReadyM.Api.Generators.Archetypes;

/// <summary>
/// Generates what a shape has on one side only, in the project that is for that side: for the shapes it declares itself,
/// and for the shapes of every assembly it states it is the companion of (<c>SdkCompanionOf</c>).
/// </summary>
/// <remarks>
/// A shape is usually declared in a project both sides compile once, so a member put on it is on both sides, and one
/// that cannot work on a side would have to throw there. Generated in the project for the side instead, it is only
/// there where it works, and a call on the wrong side is a compile error. Nothing is generated for the shapes of an
/// assembly the project merely references, so each side's members are generated once, by the one project that says it is
/// the companion.
/// </remarks>
[Generator]
internal sealed class SideMembersGenerator : IIncrementalGenerator
{
    public static readonly DiagnosticDescriptor CompanionWithoutSide = new(
        "READYM058",
        "SdkCompanionOf in a project with no side",
        "SdkCompanionOf is stated, but this project is for neither the client nor the server (SdkRuntime is '{0}'), so there are "
        + "no side members to generate",
        "ReadyM",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "SdkCompanionOf names the assemblies whose shapes this project generates its side's members for. A "
            + "shared project has no side. State it in the client or server project.");

    public static readonly DiagnosticDescriptor CompanionNotReferenced = new(
        "READYM059",
        "SdkCompanionOf names an assembly this project does not reference",
        "SdkCompanionOf names '{0}', which this project does not reference",
        "ReadyM",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "The shapes to generate for are read from the assembly the property names, so the project has to "
            + "reference it.");

    public static readonly DiagnosticDescriptor CompanionWithoutAccess = new(
        "READYM060",
        "SdkCompanionOf names an assembly that does not give this project access to its internals",
        "SdkCompanionOf names '{0}', which does not give this assembly InternalsVisibleTo: what is generated for its shapes "
        + "names their internal components and will not compile",
        "ReadyM",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "A shared assembly gives each of its companions InternalsVisibleTo, because the members generated for "
            + "its shapes name the shapes' components, which are internal to it.");

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var archetypes = Declared(context, ArchetypeNames.ArchetypeAttribute);
        var mixins = Declared(context, ArchetypeNames.MixinAttribute);

        var plan = context.CompilationProvider
            .Combine(context.AnalyzerConfigOptionsProvider)
            .Combine(archetypes)
            .Combine(mixins)
            .Select(static (input, _) => Plan.Of(
                input.Left.Left.Left,
                input.Left.Left.Right,
                [.. input.Left.Right, .. input.Right]));

        // The plan is compared by what it will emit, so a change that touches no shape leaves every output cached.
        context.RegisterSourceOutput(
            plan.SelectMany(static (plan, _) => plan.Problems),
            static (spc, problem) => spc.ReportDiagnostic(problem.ToDiagnostic()));

        context.RegisterSourceOutput(
            plan.SelectMany(static (plan, _) => plan.Targets).Combine(plan.Select(static (plan, _) => plan.Kind)),
            static (spc, pair) => Emit(spc, pair.Left, pair.Right));
    }

    private static IncrementalValueProvider<ImmutableArray<INamedTypeSymbol>> Declared(
        IncrementalGeneratorInitializationContext context,
        string attribute)
        => context.SyntaxProvider.ForAttributeWithMetadataName(
                attribute,
                static (node, _) => node is StructDeclarationSyntax,
                static (syntax, _) => syntax.TargetSymbol as INamedTypeSymbol)
            .Where(static symbol => symbol is { ContainingType: null })
            .Select(static (symbol, _) => symbol!)
            .Collect();

    private static void Emit(SourceProductionContext context, Target target, SdkSupportKind kind)
    {
        if (SdkRuntime.HasClient(kind) && target.Client is { } client)
            context.AddSource(target.HintName("ClientMembers"), client);

        if (SdkRuntime.HasServer(kind) && target.Server is { } server)
            context.AddSource(target.HintName("ServerMembers"), server);
    }

    /// <summary>What the project is for, what it is the companion of, what is wrong with that, and what to emit.</summary>
    private sealed class Plan : IEquatable<Plan>
    {
        private Plan(SdkSupportKind kind, ImmutableArray<Problem> problems, ImmutableArray<Target> targets)
        {
            Kind = kind;
            Problems = problems;
            Targets = targets;
        }

        public SdkSupportKind Kind { get; }

        public ImmutableArray<Problem> Problems { get; }

        public ImmutableArray<Target> Targets { get; }

        public static Plan Of(
            Compilation compilation,
            Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptionsProvider options,
            ImmutableArray<INamedTypeSymbol> declared)
        {
            var kind = SdkRuntime.Of(compilation, options);
            var companions = SdkRuntime.CompanionOf(options);
            var views = ChunkNames.TargetCarriesViews(compilation);
            var problems = ImmutableArray.CreateBuilder<Problem>();
            var targets = ImmutableArray.CreateBuilder<Target>();

            if (!companions.IsEmpty && !SdkRuntime.HasClient(kind) && !SdkRuntime.HasServer(kind))
                problems.Add(new Problem(CompanionWithoutSide, kind.ToString()));

            foreach (var symbol in declared)
                Add(targets, symbol, views);

            var referenced = compilation.SourceModule.ReferencedAssemblySymbols;

            foreach (var name in companions.Distinct())
            {
                var assembly = referenced.FirstOrDefault(candidate => candidate.Name == name);

                if (assembly is null)
                {
                    problems.Add(new Problem(CompanionNotReferenced, name));
                    continue;
                }

                // Reported in addition: what is generated for it still is, and the compiler names what cannot be reached.
                if (!assembly.GivesAccessTo(compilation.Assembly))
                    problems.Add(new Problem(CompanionWithoutAccess, name));

                foreach (var symbol in Shapes(assembly.GlobalNamespace))
                    Add(targets, symbol, views);
            }

            return new Plan(
                kind,
                problems.ToImmutable(),
                [.. targets.OrderBy(target => target.HintName(string.Empty), StringComparer.Ordinal)]);
        }

        public bool Equals(Plan? other)
            => other is not null
               && Kind == other.Kind
               && Problems.SequenceEqual(other.Problems)
               && Targets.SequenceEqual(other.Targets);

        public override bool Equals(object? obj) => Equals(obj as Plan);

        public override int GetHashCode() => (int)Kind;

        private static void Add(ImmutableArray<Target>.Builder targets, INamedTypeSymbol symbol, bool views)
        {
            var model = DeclarationModel.For(symbol);
            var client = SideMemberEmitter.Client(model, views);
            var server = SideMemberEmitter.Server(model);

            if (client is not null || server is not null)
                targets.Add(new Target(symbol, client, server));
        }

        /// <summary>Every shape an assembly declares, which its attributes say: they are in the metadata.</summary>
        private static IEnumerable<INamedTypeSymbol> Shapes(INamespaceSymbol container)
        {
            foreach (var type in container.GetTypeMembers())
                if (type.TypeKind == TypeKind.Struct && IsShape(type))
                    yield return type;

            foreach (var inner in container.GetNamespaceMembers())
            foreach (var type in Shapes(inner))
                yield return type;
        }

        private static bool IsShape(INamedTypeSymbol type)
            => type.GetAttributes().Any(attribute => attribute.AttributeClass?.ToDisplayString()
                is ArchetypeNames.ArchetypeAttribute or ArchetypeNames.MixinAttribute);
    }

    /// <summary>A shape's generated side members, as the text to add: equal when the text is, whatever the symbols are.</summary>
    internal sealed class Target(INamedTypeSymbol symbol, string? client, string? server) : IEquatable<Target>
    {
        private readonly string _namespace = ArchetypeNames.NamespaceOf(symbol);

        public string Name { get; } = symbol.Name;

        public string? Client { get; } = client;

        public string? Server { get; } = server;

        public string HintName(string kind) => _namespace.Length == 0 ? $"{Name}.{kind}.g.cs" : $"{_namespace}.{Name}.{kind}.g.cs";

        public bool Equals(Target? other)
            => other is not null
               && _namespace == other._namespace
               && Name == other.Name
               && Client == other.Client
               && Server == other.Server;

        public override bool Equals(object? obj) => Equals(obj as Target);

        public override int GetHashCode() => Name.GetHashCode();
    }

    /// <summary>A diagnostic to report, by what it says rather than by an object that is new every run.</summary>
    private sealed class Problem(DiagnosticDescriptor descriptor, string subject) : IEquatable<Problem>
    {
        private readonly DiagnosticDescriptor _descriptor = descriptor;
        private readonly string _subject = subject;

        public Diagnostic ToDiagnostic() => Diagnostic.Create(_descriptor, Location.None, _subject);

        public bool Equals(Problem? other) => other is not null && _descriptor.Id == other._descriptor.Id && _subject == other._subject;

        public override bool Equals(object? obj) => Equals(obj as Problem);

        public override int GetHashCode() => _descriptor.Id.GetHashCode();
    }
}
