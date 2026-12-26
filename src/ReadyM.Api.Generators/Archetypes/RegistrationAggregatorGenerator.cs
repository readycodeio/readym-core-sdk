using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ReadyM.Api.Generators.Archetypes;

/// <summary>
/// Gathers the registrations a compilation emits into one well-known type per concern, which a scan calls with its
/// container: the shapes' components, their replication, their archetypes, the services, the entity handlers, the
/// configs, the RPC handlers, the networked events and their handler sets.
/// </summary>
[Generator]
internal class RegistrationAggregatorGenerator : IIncrementalGenerator
{
    private const string Namespace = "ReadyM.SDK.Generated";
    private const string ComponentClassName = "GeneratedComponentRegistrationHelper";
    private const string ReplicationClassName = "GeneratedReplicationRegistrationHelper";
    private const string ArchetypeClassName = "GeneratedArchetypeRegistrationHelper";
    private const string ServiceClassName = "GeneratedServiceRegistrationHelper";
    private const string EntityHandlerClassName = "GeneratedEntityHandlerRegistrationHelper";
    private const string ModConfigClassName = "GeneratedModConfigRegistrationHelper";
    private const string RpcHandlerClassName = "GeneratedRpcHandlerRegistrationHelper";
    private const string NetworkedEventClassName = "GeneratedNetworkedEventRegistrationHelper";
    private const string NetworkedEventHandlerClassName = "GeneratedNetworkedEventHandlerRegistrationHelper";

    /// <summary>The registration classes one shape produces, by the generated type that lists them.</summary>
    private sealed class ShapeNames
    {
        public readonly List<string> Components = [];
        public readonly List<string> Replication = [];
        public readonly List<string> Archetypes = [];
        public readonly List<string> EntityHandlers = [];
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

        var watches = context.SyntaxProvider.ForAttributeWithMetadataName(
            ArchetypeNames.ServiceAttribute,
            static (node, _) => node is ClassDeclarationSyntax,
            ReadServiceWatches);

        var events = context.SyntaxProvider.ForAttributeWithMetadataName(
            ArchetypeNames.NetworkedEventAttribute,
            static (node, _) => node is StructDeclarationSyntax,
            ReadNetworkedEvent);

        var eventHandlers = context.SyntaxProvider.ForAttributeWithMetadataName(
            ArchetypeNames.EventHandlerAttribute,
            // Classes only, as NetworkedEventHandlerGenerator reads them
            static (node, _) => node is MethodDeclarationSyntax { Parent: ClassDeclarationSyntax },
            ReadEventHandler);

        var shapes = Join(archetypes.Collect(), mixins);

        context.RegisterSourceOutput(shapes.Combine(Flatten(serviceRegistrations)).Combine(Flatten(watches)), static (spc, found) =>
        {
            var ((declared, serviceNames), watchNames) = found;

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

            var entityHandlers = Sorted(declared.SelectMany(names => names.EntityHandlers).Concat(watchNames));

            if (entityHandlers.Count > 0)
                spc.AddSource($"{Namespace}.{EntityHandlerClassName}.g.cs", EmitHelper(EntityHandlerClassName, entityHandlers));

        });

        context.RegisterSourceOutput(Flatten(configs), static (spc, found) =>
        {
            var names = Sorted(found);

            if (names.Count > 0)
                spc.AddSource(
                    $"{Namespace}.{ModConfigClassName}.g.cs",
                    EmitHelper(
                        ModConfigClassName,
                        names,
                        $"{ArchetypeNames.DependencyContainer} services, string modDirectory, {ArchetypeNames.Logger} logger",
                        "services, modDirectory, logger"));
        });

        context.RegisterSourceOutput(Flatten(handlers), static (spc, found) =>
        {
            var names = Sorted(found);

            if (names.Count > 0)
                spc.AddSource($"{Namespace}.{RpcHandlerClassName}.g.cs", EmitHelper(RpcHandlerClassName, names));
        });

        context.RegisterSourceOutput(Flatten(events), static (spc, found) =>
        {
            var names = Sorted(found);

            if (names.Count > 0)
                spc.AddSource($"{Namespace}.{NetworkedEventClassName}.g.cs", EmitHelper(NetworkedEventClassName, names));
        });

        context.RegisterSourceOutput(Flatten(eventHandlers), static (spc, found) =>
        {
            var names = Sorted(found);

            if (names.Count > 0)
                spc.AddSource($"{Namespace}.{NetworkedEventHandlerClassName}.g.cs", EmitHelper(NetworkedEventHandlerClassName, names));
        });
    }

    private static IncrementalValueProvider<ImmutableArray<T>> Join<T>(
        IncrementalValueProvider<ImmutableArray<T>> found, IncrementalValuesProvider<T> more)
        => found.Combine(more.Collect()).Select(static (pair, _) =>
        {
            var (before, after) = pair;
            return before.AddRange(after);
        });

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
            found.EntityHandlers.Add($"{prefix}{symbol.Name}NativeInit");

        // Handlers the shape declared for itself, which sit inside the shape rather than beside it.
        if (CreateHandlerEmitter.Check(model).Length == 0)
            foreach (var handler in model.CreateHandlers)
                found.EntityHandlers.Add($"{prefix}{symbol.Name}.{handler.Name}Registration");

        if (DeleteHandlerEmitter.Check(model).Length == 0)
            foreach (var handler in model.DeleteHandlers)
                found.EntityHandlers.Add($"{prefix}{symbol.Name}.{handler.Name}DeleteRegistration");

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

    /// <summary>The entity handler registrations of a service's watches, which sit inside the service.</summary>
    private static ImmutableArray<string> ReadServiceWatches(GeneratorAttributeSyntaxContext context, CancellationToken ct)
    {
        if (context.TargetSymbol is not INamedTypeSymbol { ContainingType: null } symbol)
            return [];

        var read = Services.ServiceShape.Read(symbol);

        if (read.Problems.Any(problem => problem.Severity == DiagnosticSeverity.Error))
            return [];

        var ns = ArchetypeNames.NamespaceOf(symbol);
        var prefix = ns.Length == 0 ? "global::" : $"global::{ns}.";

        return [.. Services.ServiceGenerator.Watches(read).Select(watch => $"{prefix}{symbol.Name}.{watch.ClassName}")];
    }

    /// <summary>The registration helper a networked event produces, unless it has a member that cannot be sent.</summary>
    private static ImmutableArray<string> ReadNetworkedEvent(GeneratorAttributeSyntaxContext context, CancellationToken ct)
    {
        if (context.TargetSymbol is not INamedTypeSymbol { ContainingType: null } symbol
            || !NetworkedEventContractGenerator.IsSendable(symbol))
            return [];

        var ns = ArchetypeNames.NamespaceOf(symbol);
        var prefix = ns.Length == 0 ? "global::" : $"global::{ns}.";

        return [$"{prefix}{symbol.Name}RegistrationHelper"];
    }

    /// <summary>The registration helper of the handler set this handler is in, which the mod has one of per event.</summary>
    private static ImmutableArray<string> ReadEventHandler(GeneratorAttributeSyntaxContext context, CancellationToken ct)
        => context.TargetSymbol is IMethodSymbol method && NetworkedEventHandlerGenerator.EventOf(method) is { } networkedEvent
            ? [NetworkedEventHandlerGenerator.RegistrationHelperOf(networkedEvent, context.SemanticModel.Compilation)]
            : [];

    /// <summary>One concern's helper: calls each of its registrations with the container a scan passes.</summary>
    private static string EmitHelper(
        string className,
        IReadOnlyList<string> names,
        string parameters = ArchetypeNames.DependencyContainer + " services",
        string arguments = "services")
    {
        var writer = new SourceWriter();

        writer.Line("// <auto-generated/>");
        writer.Line("#nullable enable");
        writer.Line();
        writer.Line($"namespace {Namespace};");
        writer.Line();
        writer.Line("[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]");

        using (writer.Braces($"internal static class {className}"))
        using (writer.Braces($"public static void Register({parameters})"))
            foreach (var name in names)
                writer.Line($"{name}.Register({arguments});");

        return writer.ToString();
    }
}
