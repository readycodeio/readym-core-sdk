using System.Collections.Immutable;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ReadyM.Api.Generators.Archetypes;

/// <summary>
/// Completes an <c>[Archetype]</c> struct: the component its own accessors live in, everything its
/// includes contribute, and the conversions between it and the archetypes it includes.
/// </summary>
[Generator]
internal class ArchetypeGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        // The side is a build property, so it reaches the transform by being combined in rather
        // than read from the syntax context, which carries no such thing.
        var side = context.CompilationProvider
            .Combine(context.AnalyzerConfigOptionsProvider)
            .Select(static (pair, _) => SdkRuntime.Of(pair.Left, pair.Right));

        var archetypes = context.SyntaxProvider.ForAttributeWithMetadataName(
                ArchetypeNames.ArchetypeAttribute,
                static (node, _) => node is StructDeclarationSyntax,
                static (syntax, _) => (Symbol: syntax.TargetSymbol as INamedTypeSymbol, syntax.SemanticModel.Compilation))
            .Combine(side)
            .Select(static (pair, ct) => Emit(pair.Left.Symbol, pair.Left.Compilation, pair.Right, ct));

        // A value that is none of the allowed ones is reported once, here, rather than by every generator that
        // reads the side.
        context.RegisterSourceOutput(context.AnalyzerConfigOptionsProvider, static (spc, options) =>
        {
            if (SdkRuntime.Unrecognised(options) is { } value)
                spc.ReportDiagnostic(Diagnostic.Create(SdkRuntime.UnknownValue, Location.None, value));
        });

        context.RegisterSourceOutput(archetypes, static (spc, generated) =>
        {
            if (generated is null)
                return;

            foreach (var diagnostic in generated.Value.Diagnostics)
                spc.ReportDiagnostic(diagnostic);

            spc.AddSource(generated.Value.HintName, generated.Value.Source);

            // A replicated component is a file of its own: the emitter writes the usings and the
            // namespace itself, and two file-scoped namespaces cannot share a file.
            if (generated.Value.Component is { } component)
                spc.AddSource(component.HintName, component.Source);
        });
    }

    private static (string HintName, string Source, ImmutableArray<Diagnostic> Diagnostics,
        (string HintName, string Source)? Component)? Emit(INamedTypeSymbol? target, Compilation compilation, SdkSupportKind side, CancellationToken ct)
    {
        var client = SdkRuntime.RestrictsWrites(side);

        if (target is not { ContainingType: null } symbol)
            return null;

        var model = DeclarationModel.For(symbol);
        var problems = ExplicitComponentRules.Check(model, compilation)
            .AddRange(ReplicationRules.Check(model))
            .AddRange(InternedShapeRules.Check(model))
            .AddRange(IncludeRules.Check(model))
            .AddRange(ShapeAttributeRules.Check(model))
            .AddRange(QuantizedShapeRules.Check(model))
            .AddRange(CreateHandlerEmitter.Check(model))
            .AddRange(DeleteHandlerEmitter.Check(model))
            .AddRange(ReplicationRules.CheckStated(model));
        // Every shape gets its chunk accessors and view, whichever side the project is for. Only a target that cannot
        // carry a view does not.
        var views = ChunkNames.TargetCarriesViews(compilation);

        var sb = new StringBuilder();
        var writer = new SourceWriter(sb, depth: 0);

        HandleEmitter.File(writer, model);

        (string HintName, string Source)? replicated = null;

        if (model.EmitsComponent && model.IsReplicated)
        {
            var described = ReplicatedComponentModel.For(model, compilation);

            if (described is not null)
                replicated = (
                    ArchetypeNames.HintOf(symbol, "Component"),
                    ReplicatedComponentEmitter.Emit(
                        described,
                        PropagationContracts.Of(model.Propagation)));

            ComponentEmitter.EmitFields(writer, model.Component, model.Accessors);
            writer.Line();
        }
        else if (model.EmitsComponent)
        {
            ComponentEmitter.Emit(writer, model.Component, model.Accessors);
            writer.Line();
        }

        if (model.NeedsMarker)
        {
            ComponentEmitter.EmitMarker(writer, model.Marker);
            writer.Line();
        }

        AccessorEmitter.Emit(writer, model, HandleEmitter.ComponentSet(model), views, chunkWrites: !client);
        writer.Line();
        CollectionAccessEmitter.Emit(writer, model);
        writer.Line();

        sb.AppendLine($$"""
{{model.Header}} : {{ArchetypeNames.Archetype}}{{IndexEmitter.Contract(model)}}
{
""");

        var members = new SourceWriter(sb, depth: 1);

        HandleEmitter.Handle(members, model);
        EmitIdentity(sb);
        HandleEmitter.Accessors(members, model.Accessors, model.QualifiedAccessors, partial: true, model.IsReplicated);
        EmitIncluded(members, model, client);
        EmitForwards(members, model);
        EmitConversions(sb, model);
        EmitScope(sb, model);
        ValuesEmitter.Emit(sb, model);
        CreateHandlerEmitter.Emit(sb, model, compilation);
        DeleteHandlerEmitter.Emit(sb, model, compilation);
        IndexEmitter.Emit(sb, model);

        sb.AppendLine("}");

        if (views)
        {
            writer.Line();
            ChunkViewEmitter.Emit(writer, model, compilation, SdkRuntime.IsHost(side), chunkWrites: !client);
            writer.Line();
        }

        ExtendsEmitter.Emit(sb, model);
        DeclarationEmitter.Emit(sb, model);
        ComponentRegistrationEmitter.Emit(sb, model);
        ReplicationEmitter.Emit(sb, model);
        NativeInitEmitter.Emit(sb, model);

        return (ArchetypeNames.HintOf(symbol, "Archetype"), sb.ToString(), problems, replicated);
    }

    private static void EmitIdentity(StringBuilder sb)
    {
        sb.AppendLine("""

    public bool IsValid => _handle.IsAlive();
""");
    }

    private static void EmitScope(StringBuilder sb, DeclarationModel model)
    {
        if (!model.IsScope)
            return;

        sb.AppendLine($"""

    public static implicit operator {ArchetypeNames.Scope}({model.QualifiedName} value)
        => {ArchetypeNames.Scope}.Of(value);
""");
    }

    /// <summary>Collections of everything included, flattened onto the archetype.</summary>
    private static void EmitForwards(SourceWriter writer, DeclarationModel model)
    {
        foreach (var forward in model.Forwards)
            AccessorEmitter.Forwarded(writer, forward, model.QualifiedAccessors);

        foreach (var (include, forward) in model.FlattenedForwards())
            AccessorEmitter.Forwarded(writer, forward, include.Accessors, include.Named(forward), include.IsHidden,
                forward.IsComputed ? ArchetypeNames.DocSource(include.Type, forward.Name) : null);
    }

    /// <summary>Accessors of everything included, flattened onto the archetype.</summary>
    private static void EmitIncluded(SourceWriter writer, DeclarationModel model, bool client)
    {
        foreach (var (include, accessor) in model.FlattenedAccessors())
        {
            writer.Line();
            HandleEmitter.Accessor(
                writer, accessor, include.Accessors, partial: false, include.IsReplicated, client,
                include.Named(accessor.Name), include.IsHidden, ArchetypeNames.DocSource(include.Type, accessor.Name));
        }
    }

    /// <summary>
    /// Including an archetype gives a conversion up, always allowed, and a checked one back down.
    /// </summary>
    private static void EmitConversions(StringBuilder sb, DeclarationModel model)
    {
        foreach (var include in model.Includes.Where(i => i.Kind == IncludeKind.Archetype))
        {
            sb.AppendLine($$"""

    public static implicit operator {{include.TypeName}}({{model.QualifiedName}} value)
        => new(value._handle);

    public static explicit operator {{model.QualifiedName}}({{include.TypeName}} value)
    {
        var handle = {{ArchetypeNames.EntityHandle}}.Of(value);

        if (!handle.Is<{{model.QualifiedName}}>())
            throw new global::System.InvalidCastException($"{handle} is not a {{model.Name}}.");

        return new {{model.QualifiedName}}(handle);
    }
""");
        }
    }
}
