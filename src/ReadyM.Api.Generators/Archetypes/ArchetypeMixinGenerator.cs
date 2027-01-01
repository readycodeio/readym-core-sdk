using System.Collections.Immutable;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ReadyM.Api.Generators.Archetypes;

/// <summary>
/// Completes a <c>[ArchetypeMixin]</c> struct: the component its values live in, and the accessors
/// reading them.
/// </summary>
[Generator]
internal class ArchetypeMixinGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        ShapeAttributeRules.ReportNotGenerated(context, ArchetypeNames.MixinAttribute);

        // The side is a build property, so it reaches the transform by being combined in rather
        // than read from the syntax context, which carries no such thing.
        var side = context.CompilationProvider
            .Combine(context.AnalyzerConfigOptionsProvider)
            .Select(static (pair, _) => SdkRuntime.Of(pair.Left, pair.Right));

        var mixins = context.SyntaxProvider.ForAttributeWithMetadataName(
                ArchetypeNames.MixinAttribute,
                static (node, _) => node is StructDeclarationSyntax,
                static (syntax, _) => (Symbol: syntax.TargetSymbol as INamedTypeSymbol, syntax.SemanticModel.Compilation))
            .Combine(side)
            .Select(static (pair, ct) => Emit(pair.Left.Symbol, pair.Left.Compilation, pair.Right, ct));

        context.RegisterSourceOutput(mixins, static (spc, generated) =>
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

        HandleEmitter.File(sb, model);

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

            ComponentEmitter.EmitFields(sb, model.Component, model.Accessors);
            sb.AppendLine();
        }
        else if (model.EmitsComponent)
        {
            ComponentEmitter.Emit(sb, model.Component, model.Accessors);
            sb.AppendLine();
        }
        AccessorEmitter.Emit(sb, model, HandleEmitter.ComponentSet(model), views, chunkWrites: !client);
        sb.AppendLine();
        CollectionAccessEmitter.Emit(sb, model);
        sb.AppendLine($$"""

{{model.Header}} : {{ArchetypeNames.Mixin}}{{IndexEmitter.Contract(model)}}
{
""");

        HandleEmitter.Handle(sb, model);
        HandleEmitter.Accessors(sb, model.Accessors, model.QualifiedAccessors, partial: true, model.IsReplicated);

        foreach (var forward in model.Forwards)
            AccessorEmitter.Forwarded(sb, forward, model.QualifiedAccessors);

        ValuesEmitter.Emit(sb, model);
        CreateHandlerEmitter.Emit(sb, model, compilation);
        DeleteHandlerEmitter.Emit(sb, model, compilation);
        IndexEmitter.Emit(sb, model);

        sb.AppendLine("""
}
""");

        if (views)
        {
            sb.AppendLine();
            ChunkViewEmitter.Emit(sb, model, compilation, SdkRuntime.IsHost(side), chunkWrites: !client);
            sb.AppendLine();
        }

        ExtendsEmitter.Emit(sb, model);
        ExtendedMemberEmitter.Emit(sb, model, views, client);
        ComponentRegistrationEmitter.Emit(sb, model);
        ReplicationEmitter.Emit(sb, model);
        NativeInitEmitter.Emit(sb, model);

        return (ArchetypeNames.HintOf(symbol, "Mixin"), sb.ToString(), problems, replicated);
    }
}
