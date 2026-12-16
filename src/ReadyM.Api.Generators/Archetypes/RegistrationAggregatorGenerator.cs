using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ReadyM.Api.Generators.Archetypes;

/// <summary>
/// Gathers the registrations a compilation emits into one well-known type per concern, which a loader calls with its
/// container: the shapes' components, their replication, their archetypes, and the services. The kinds that still fill
/// the SDK's statics are gathered
/// into ShapeRegistrations.RegisterAll.
/// </summary>
[Generator]
internal class RegistrationAggregatorGenerator : IIncrementalGenerator
{
    private const string Namespace = "ReadyM.SDK.Generated";
    private const string ClassName = "ShapeRegistrations";
    private const string ComponentClassName = "GeneratedComponentRegistrationHelper";
    private const string ReplicationClassName = "GeneratedReplicationRegistrationHelper";
    private const string ArchetypeClassName = "GeneratedArchetypeRegistrationHelper";
    private const string ServiceClassName = "GeneratedServiceRegistrationHelper";

    /// <summary>The registration classes one shape produces, by the generated type that lists them.</summary>
    private sealed class ShapeNames
    {
        public readonly List<string> Components = [];
        public readonly List<string> Replication = [];
        public readonly List<string> Archetypes = [];

        // FixMe(2026-10-19-twins-scan-sdk): the kinds ShapeRegistrations.RegisterAll still lists, which fill the SDK's
        // statics: native init, handlers, mod entries, configs, services and RPC handlers. Each gets a list and a helper
        // of its own.
        public readonly List<string> RegisterAllFixMe = [];
    }

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var archetypes = context.SyntaxProvider.ForAttributeWithMetadataName(
            ArchetypeNames.ArchetypeAttribute,
            static (node, _) => node is StructDeclarationSyntax,
            Read);

        var mixins = context.SyntaxProvider.ForAttributeWithMetadataName(
            ArchetypeNames.MixinAttribute,
            static (node, _) => node is StructDeclarationSyntax,
            Read);

        var services = context.SyntaxProvider.ForAttributeWithMetadataName(
            ArchetypeNames.ServiceAttribute,
            static (node, _) => node is ClassDeclarationSyntax,
            ReadService);

        var entries = context.SyntaxProvider.ForAttributeWithMetadataName(
            ArchetypeNames.ModEntryAttribute,
            static (node, _) => node is ClassDeclarationSyntax,
            ReadModEntry);

        var configs = context.SyntaxProvider.ForAttributeWithMetadataName(
            ArchetypeNames.ModConfigAttribute,
            static (node, _) => node is ClassDeclarationSyntax or RecordDeclarationSyntax,
            ReadModConfig);

        var handlers = context.SyntaxProvider.ForAttributeWithMetadataName(
            ArchetypeNames.RpcHandlersForAttribute,
            static (node, _) => node is ClassDeclarationSyntax,
            ReadRpcHandlers);

        var serviceRegistrations = context.SyntaxProvider.ForAttributeWithMetadataName(
            ArchetypeNames.ServiceAttribute,
            static (node, _) => node is ClassDeclarationSyntax,
            ReadServiceRegistration);

        // Each joined into one flat list as it comes, so the output reads two lists and no nested pairs
        var shapes = Join(archetypes.Collect(), mixins);
        var others = Join(Join(Join(Flatten(services), entries), configs), handlers);

        context.RegisterSourceOutput(shapes.Combine(others).Combine(Flatten(serviceRegistrations)), static (spc, found) =>
        {
            var ((declared, otherNames), serviceNames) = found;

            var components = Sorted(declared.SelectMany(names => names.Components));
            var replication = Sorted(declared.SelectMany(names => names.Replication));
            var archetypes = Sorted(declared.SelectMany(names => names.Archetypes));

            if (components.Count > 0)
                spc.AddSource($"{Namespace}.{ComponentClassName}.g.cs", EmitHelper(ComponentClassName, components));

            if (replication.Count > 0)
                spc.AddSource($"{Namespace}.{ReplicationClassName}.g.cs", EmitHelper(ReplicationClassName, replication));

            if (archetypes.Count > 0)
                spc.AddSource($"{Namespace}.{ArchetypeClassName}.g.cs", EmitHelper(ArchetypeClassName, archetypes));

            var serviceRegistrations = Sorted(serviceNames);

            if (serviceRegistrations.Count > 0)
                spc.AddSource($"{Namespace}.{ServiceClassName}.g.cs", EmitHelper(ServiceClassName, serviceRegistrations));

            {
                // FixMe(2026-10-19-twins-scan-sdk): these kinds still fill the SDK's statics through RegisterAll. Each
                // gets a helper of its own that registers in the container.
                var registerAll = Sorted(declared.SelectMany(names => names.RegisterAllFixMe).Concat(otherNames));

                if (registerAll.Count > 0)
                    spc.AddSource($"{Namespace}.{ClassName}.g.cs", Emit(registerAll));
            }
        });
    }

    private static IncrementalValueProvider<ImmutableArray<T>> Join<T>(
        IncrementalValueProvider<ImmutableArray<T>> found, IncrementalValuesProvider<T> more)
        => found.Combine(more.Collect()).Select(static (pair, _) =>
        {
            var (before, after) = pair;
            return before.AddRange(after);
        });

    private static IncrementalValueProvider<ImmutableArray<string>> Join(
        IncrementalValueProvider<ImmutableArray<string>> found, IncrementalValuesProvider<ImmutableArray<string>> more)
        => Join(found, more.SelectMany(static (names, _) => names));

    private static IncrementalValueProvider<ImmutableArray<string>> Flatten(IncrementalValuesProvider<ImmutableArray<string>> names)
        => names.SelectMany(static (found, _) => found).Collect();

    // Each name once, in ordinal order, so the generated lists do not depend on declaration order
    private static List<string> Sorted(IEnumerable<string> names)
        => names.Distinct().OrderBy(name => name, System.StringComparer.Ordinal).ToList();

    /// <summary>The registration classes one shape produces, by the names that emit them.</summary>
    private static ShapeNames Read(GeneratorAttributeSyntaxContext context, CancellationToken ct)
    {
        var found = new ShapeNames();

        if (context.TargetSymbol is not INamedTypeSymbol { ContainingType: null } symbol)
            return found;

        var model = DeclarationModel.For(symbol);
        var ns = ArchetypeNames.NamespaceOf(symbol);
        var prefix = ns.Length == 0 ? "global::" : $"global::{ns}.";

        if (ComponentRegistrationEmitter.Applies(model))
            found.Components.Add($"{prefix}{ComponentRegistrationEmitter.NameOf(symbol)}");

        if (model.RegistersReplication)
            found.Replication.Add($"{prefix}{symbol.Name}Replication");

        if (model.IsArchetype)
            found.Archetypes.Add($"{prefix}{symbol.Name}Declared");

        // An archetype's [Extends] is an error (ShapeAttributeRules), and nothing is emitted for it
        if (model.Extends.Count > 0 && !model.IsArchetype)
            found.Archetypes.Add($"{prefix}{symbol.Name}Extends");

        if (NativeInitEmitter.Applies(model))
            found.RegisterAllFixMe.Add($"{prefix}{symbol.Name}NativeInit");

        // Handlers the shape declared for itself, which sit inside the shape rather than beside it.
        if (CreateHandlerEmitter.Check(model).Length == 0)
            foreach (var handler in model.CreateHandlers)
                found.RegisterAllFixMe.Add($"{prefix}{symbol.Name}.{handler.Name}Registration");

        if (DeleteHandlerEmitter.Check(model).Length == 0)
            foreach (var handler in model.DeleteHandlers)
                found.RegisterAllFixMe.Add($"{prefix}{symbol.Name}.{handler.Name}DeleteRegistration");

        return found;
    }

    /// <summary>The registration an RPC class produces, if a generator will complete it.</summary>
    /// <remarks>
    /// Both sides carry the same attribute and only one of the two generators claims a class, but
    /// the registration it writes has the same name either way, so this does not have to know which.
    /// </remarks>
    private static ImmutableArray<string> ReadRpcHandlers(GeneratorAttributeSyntaxContext context, CancellationToken ct)
    {
        if (context.TargetSymbol is not INamedTypeSymbol { ContainingType: null } symbol
            || !ServerRpcModel.Implements(symbol))
            return [];

        var ns = ArchetypeNames.NamespaceOf(symbol);
        var prefix = ns.Length == 0 ? "global::" : $"global::{ns}.";

        return [$"{prefix}{symbol.Name}.Registration"];
    }

    /// <summary>The registration a mod's config produces, unless the analyzer refuses the class.</summary>
    private static ImmutableArray<string> ReadModConfig(GeneratorAttributeSyntaxContext context, CancellationToken ct)
    {
        if (context.TargetSymbol is not INamedTypeSymbol { ContainingType: null } symbol)
            return [];

        if (Mods.ModConfigShape.Read(symbol).Problems.Any(problem => problem.Severity == DiagnosticSeverity.Error))
            return [];

        var ns = ArchetypeNames.NamespaceOf(symbol);
        var prefix = ns.Length == 0 ? "global::" : $"global::{ns}.";

        return [$"{prefix}{symbol.Name}.Registration"];
    }

    /// <summary>The registration a mod's entry point produces, unless the analyzer refuses the class.</summary>
    private static ImmutableArray<string> ReadModEntry(GeneratorAttributeSyntaxContext context, CancellationToken ct)
    {
        if (context.TargetSymbol is not INamedTypeSymbol { ContainingType: null } symbol)
            return [];

        if (Mods.ModEntryShape.Read(symbol).Problems.Any(problem => problem.Severity == DiagnosticSeverity.Error))
            return [];

        var ns = ArchetypeNames.NamespaceOf(symbol);
        var prefix = ns.Length == 0 ? "global::" : $"global::{ns}.";

        return [$"{prefix}{symbol.Name}.Registration"];
    }

    /// <summary>The registration a service produces, unless the analyzer refuses the class.</summary>
    private static ImmutableArray<string> ReadService(GeneratorAttributeSyntaxContext context, CancellationToken ct)
    {
        if (context.TargetSymbol is not INamedTypeSymbol { ContainingType: null } symbol)
            return [];

        if (Services.ServiceShape.Read(symbol).Problems.Any(problem => problem.Severity == DiagnosticSeverity.Error))
            return [];

        var ns = ArchetypeNames.NamespaceOf(symbol);
        var prefix = ns.Length == 0 ? "global::" : $"global::{ns}.";

        return [$"{prefix}{symbol.Name}.Registration"];
    }

    /// <summary>The container registration a service produces, unless the analyzer refuses the class.</summary>
    private static ImmutableArray<string> ReadServiceRegistration(GeneratorAttributeSyntaxContext context, CancellationToken ct)
    {
        if (context.TargetSymbol is not INamedTypeSymbol { ContainingType: null } symbol)
            return [];

        if (Services.ServiceShape.Read(symbol).Problems.Any(problem => problem.Severity == DiagnosticSeverity.Error))
            return [];

        var ns = ArchetypeNames.NamespaceOf(symbol);
        var prefix = ns.Length == 0 ? "global::" : $"global::{ns}.";

        return [$"{prefix}{symbol.Name}.ServiceRegistration"];
    }

    private static string Emit(IReadOnlyList<string> names)
    {
        var writer = new SourceWriter();

        writer.Line("// <auto-generated/>");
        writer.Line("#nullable enable");
        writer.Line();
        writer.Line($"namespace {Namespace};");
        writer.Line();
        writer.Line("[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]");

        using (writer.Braces($"internal static class {ClassName}"))
        using (writer.Braces("public static void RegisterAll()"))
            foreach (var name in names)
                writer.Line($"{name}.Register();");

        return writer.ToString();
    }

    /// <summary>One concern's helper: calls each of its registrations with the container a loader passes.</summary>
    private static string EmitHelper(string className, IReadOnlyList<string> names)
    {
        var writer = new SourceWriter();

        writer.Line("// <auto-generated/>");
        writer.Line("#nullable enable");
        writer.Line();
        writer.Line($"namespace {Namespace};");
        writer.Line();
        writer.Line("[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]");

        using (writer.Braces($"internal static class {className}"))
        using (writer.Braces($"public static void Register({ArchetypeNames.DependencyContainer} services)"))
            foreach (var name in names)
                writer.Line($"{name}.Register(services);");

        return writer.ToString();
    }
}
