using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ReadyM.Api.Generators.Archetypes;

/// <summary>
/// Generates what a shape has on one side only, in the project that is for that side: for the shapes it declares itself,
/// and for the shapes of every referenced shared assembly that names it its companion for that side. A shared project
/// writes down who its companions are.
/// </summary>
/// <remarks>
/// A shape is usually declared in a project both sides compile once, so a member put on it is on both sides, and one
/// that cannot work on a side would have to throw there. Generated in the project for the side instead, it is only
/// there where it works, and a call on the wrong side is a compile error. Nothing is generated for the shapes of an
/// assembly the project merely references, so each side's members are generated once, by the one project the shared
/// assembly names (see <see cref="SideCompanions"/>).
/// </remarks>
[Generator]
internal sealed class SideMembersGenerator : IIncrementalGenerator
{
    /// <summary>Where a shared project's declaration of its companions goes.</summary>
    public const string DeclarationHint = "ReadyM.SDK.Generated.SideCompanions.g.cs";

    public static readonly DiagnosticDescriptor CompanionStatedOutsideShared = new(
        "READYM058",
        "A companion is stated in a project that is not a shared one",
        "SdkClientCompanion or SdkServerCompanion is stated in this project, which is for a side (SdkRuntime is '{0}'): a "
        + "companion states nothing, the shared project names it; state the property in the shared project",
        "ReadyM",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "SdkClientCompanion and SdkServerCompanion name the projects that generate the side members of a "
            + "shared project's shapes, so they belong in the shared project. The companion reads them from the shared "
            + "assembly it references.");

    public static readonly DiagnosticDescriptor CompanionNotReferenced = new(
        "READYM059",
        "A referenced shared assembly names a companion this project does not reference",
        "'{0}' names '{1}' its {2} companion, which this project does not reference, so the {2} members of its shapes are "
        + "missing here: reference '{1}', or set {3} in '{0}'",
        "ReadyM",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "The side members of a shared assembly's shapes are generated once, by the companion it names, so a "
            + "project for that side that uses the shapes has them only through a reference to the companion.");

    public static readonly DiagnosticDescriptor NamedWithoutThatSide = new(
        "READYM061",
        "A shared assembly names this project a companion for a side it does not have",
        "'{0}' names this project its {1} companion, but this project has no {1} side (SdkRuntime is '{2}'): set {3} in "
        + "'{0}' to its {1} project",
        "ReadyM",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "A companion generates the side members of the shared assembly's shapes for its side, which a project "
            + "without that side cannot hold.");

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

        context.RegisterSourceOutput(
            plan.Select(static (plan, _) => plan.Declaration),
            static (spc, declaration) =>
            {
                if (declaration is not null)
                    spc.AddSource(DeclarationHint, declaration);
            });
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

    /// <summary>Every shape an assembly declares, which its attributes say: they are in the metadata.</summary>
    internal static IEnumerable<INamedTypeSymbol> Shapes(INamespaceSymbol container)
    {
        foreach (var type in container.GetTypeMembers())
            if (type.TypeKind == TypeKind.Struct && IsShape(type))
                yield return type;

        foreach (var inner in container.GetNamespaceMembers())
        foreach (var type in Shapes(inner))
            yield return type;
    }

    internal static bool IsShape(INamedTypeSymbol type)
        => type.GetAttributes().Any(attribute => attribute.AttributeClass?.ToDisplayString()
            is ArchetypeNames.ArchetypeAttribute or ArchetypeNames.MixinAttribute);

    private static void Emit(SourceProductionContext context, Target target, SdkSupportKind kind)
    {
        if (SdkRuntime.HasClient(kind) && target.Client is { } client)
            context.AddSource(target.ClientHint, client);

        if (SdkRuntime.HasServer(kind) && target.Server is { } server)
            context.AddSource(target.ServerHint, server);
    }

    /// <summary>
    /// What the project is for, who its companions are if it is a shared one, what is wrong with how the projects name each
    /// other, and what to emit.
    /// </summary>
    private sealed class Plan : IEquatable<Plan>
    {
        private Plan(SdkSupportKind kind, string? declaration, ImmutableArray<Problem> problems, ImmutableArray<Target> targets)
        {
            Kind = kind;
            Declaration = declaration;
            Problems = problems;
            Targets = targets;
        }

        public SdkSupportKind Kind { get; }

        /// <summary>The source of a shared project's <c>SideCompanionsAttribute</c>, or null when it writes none.</summary>
        public string? Declaration { get; }

        public ImmutableArray<Problem> Problems { get; }

        public ImmutableArray<Target> Targets { get; }

        public static Plan Of(
            Compilation compilation,
            AnalyzerConfigOptionsProvider options,
            ImmutableArray<INamedTypeSymbol> declared)
        {
            var kind = SdkRuntime.Of(compilation, options);
            var sided = SdkRuntime.HasClient(kind) || SdkRuntime.HasServer(kind);
            var name = compilation.AssemblyName ?? string.Empty;
            var views = ChunkNames.TargetCarriesViews(compilation);
            var problems = ImmutableArray.CreateBuilder<Problem>();
            var targets = ImmutableArray.CreateBuilder<Target>();

            // A shared project that declares shapes says who generates their side members.
            var declaration = !sided && !declared.IsEmpty ? SideCompanions.Declare(name, options) : null;

            if (sided && SideCompanions.Stated(options))
                problems.Add(new Problem(CompanionStatedOutsideShared, kind.ToString()));

            foreach (var symbol in declared)
                Add(targets, symbol, views);

            var referenced = compilation.SourceModule.ReferencedAssemblySymbols;

            foreach (var assembly in referenced)
            {
                if (SideCompanions.Of(assembly) is not { } named)
                    continue;

                var client = named.Client == name;
                var server = named.Server == name;

                if (client && !SdkRuntime.HasClient(kind))
                    problems.Add(new Problem(NamedWithoutThatSide, assembly.Name, "client", kind.ToString(), SideCompanions.ClientSetting));

                if (server && !SdkRuntime.HasServer(kind))
                    problems.Add(new Problem(NamedWithoutThatSide, assembly.Name, "server", kind.ToString(), SideCompanions.ServerSetting));

                if (client || server)
                {
                    foreach (var symbol in Shapes(assembly.GlobalNamespace))
                        Add(targets, symbol, views);
                }
                else
                {
                    Missing(problems, assembly, named, kind, referenced);
                }
            }

            return new Plan(
                kind,
                declaration,
                problems.ToImmutable(),
                [.. targets.OrderBy(target => target.ClientHint, StringComparer.Ordinal)]);
        }

        public bool Equals(Plan? other)
            => other is not null
               && Kind == other.Kind
               && Declaration == other.Declaration
               && Problems.SequenceEqual(other.Problems)
               && Targets.SequenceEqual(other.Targets);

        public override bool Equals(object? obj) => Equals(obj as Plan);

        public override int GetHashCode() => (int)Kind;

        /// <summary>
        /// A project for a side that references a shared assembly without the companion it names for that side: an error
        /// at build, used or not, once per assembly and side. Only when the assembly's shapes have members of that side,
        /// as otherwise the companion generates nothing for them and nothing is missing.
        /// </summary>
        private static void Missing(
            ImmutableArray<Problem>.Builder problems,
            IAssemblySymbol shared,
            SideCompanions.Names named,
            SdkSupportKind kind,
            ImmutableArray<IAssemblySymbol> referenced)
        {
            if (SdkRuntime.HasClient(kind)
                && named.Client is { } client
                && !References(referenced, client)
                && Shapes(shared.GlobalNamespace).Any(shape => !SideMemberEmitter.ClientNames(DeclarationModel.For(shape)).IsEmpty))
                problems.Add(new Problem(CompanionNotReferenced, shared.Name, client, "client", SideCompanions.ClientSetting));

            if (SdkRuntime.HasServer(kind)
                && named.Server is { } server
                && !References(referenced, server)
                && Shapes(shared.GlobalNamespace).Any(shape => SideMemberEmitter.Server(DeclarationModel.For(shape)) is not null))
                problems.Add(new Problem(CompanionNotReferenced, shared.Name, server, "server", SideCompanions.ServerSetting));
        }

        private static bool References(ImmutableArray<IAssemblySymbol> referenced, string name)
            => referenced.Any(assembly => assembly.Name == name);

        private static void Add(ImmutableArray<Target>.Builder targets, INamedTypeSymbol symbol, bool views)
        {
            var model = DeclarationModel.For(symbol);
            var client = SideMemberEmitter.Client(model, views);
            var server = SideMemberEmitter.Server(model);

            if (client is not null || server is not null)
                targets.Add(new Target(symbol, client, server));
        }
    }

    /// <summary>A shape's generated side members, as the text to add: equal when the text is, whatever the symbols are.</summary>
    internal sealed class Target(INamedTypeSymbol symbol, string? client, string? server) : IEquatable<Target>
    {
        public string Name { get; } = symbol.Name;

        public string? Client { get; } = client;

        public string? Server { get; } = server;

        /// <summary>
        /// Unique across everything this generator emits: two assemblies may declare shapes of one name in one
        /// namespace, and the name of the assembly in front is what tells them apart. Worked out here, where the
        /// symbol is, because the plan holds no symbols.
        /// </summary>
        public string ClientHint { get; } = $"{symbol.ContainingAssembly.Name}.{ArchetypeNames.HintOf(symbol, "ClientMembers")}";

        /// <summary>See <see cref="ClientHint"/>.</summary>
        public string ServerHint { get; } = $"{symbol.ContainingAssembly.Name}.{ArchetypeNames.HintOf(symbol, "ServerMembers")}";

        public bool Equals(Target? other)
            => other is not null
               && ClientHint == other.ClientHint
               && Client == other.Client
               && Server == other.Server;

        public override bool Equals(object? obj) => Equals(obj as Target);

        public override int GetHashCode() => Name.GetHashCode();
    }

    /// <summary>A diagnostic to report, by what it says rather than by an object that is new every run.</summary>
    private sealed class Problem(DiagnosticDescriptor descriptor, params string[] arguments) : IEquatable<Problem>
    {
        private readonly DiagnosticDescriptor _descriptor = descriptor;
        private readonly string[] _arguments = arguments;

        public Diagnostic ToDiagnostic() => Diagnostic.Create(_descriptor, Location.None, _arguments);

        public bool Equals(Problem? other)
            => other is not null && _descriptor.Id == other._descriptor.Id && _arguments.SequenceEqual(other._arguments);

        public override bool Equals(object? obj) => Equals(obj as Problem);

        public override int GetHashCode() => _descriptor.Id.GetHashCode();
    }
}
