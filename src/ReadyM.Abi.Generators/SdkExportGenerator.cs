using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ReadyM.Abi.Generators;

/// <summary>
/// Every [SdkExport] interface in the compilation becomes function ids, C# proxies, host dispatch and the Lua schema, all
/// in the compilation's own namespace. Nothing per method is written by hand in any language.
/// </summary>
[Generator]
public sealed class SdkExportGenerator : IIncrementalGenerator
{
    private const string AttributeName = "ReadyM.Abi.SdkExportAttribute";

    internal static readonly DiagnosticDescriptor UnsupportedType = new(
        "RMABI001", "Unsupported type in an exported interface",
        "'{0}' uses {1}, which the host ABI cannot carry yet: use bool, int, uint, long, double or string",
        "ReadyM.Abi", DiagnosticSeverity.Error, isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor Overload = new(
        "RMABI002", "Overloaded method in an exported interface",
        "'{0}' is overloaded: Lua cannot tell overloads apart, so give each a distinct name",
        "ReadyM.Abi", DiagnosticSeverity.Error, isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor UnsupportedMember = new(
        "RMABI003", "Unsupported member in an exported interface",
        "'{0}' is a {1}: an exported interface holds methods only in this version",
        "ReadyM.Abi", DiagnosticSeverity.Error, isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor LuaContract = new(
        "RMABI004", "A Lua export that cannot be a contract",
        "{0}",
        "ReadyM.Abi", DiagnosticSeverity.Error, isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor Declaration = new(
        "RMABI005", "A shape, struct or enum declaration that cannot be used",
        "{0}",
        "ReadyM.Abi", DiagnosticSeverity.Error, isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor CSharpDeclaration = new(
        "RMABI006", "A C# declaration that cannot be an exported shape",
        "{0}",
        "ReadyM.Abi", DiagnosticSeverity.Error, isEnabledByDefault: true);

    /// <summary>What a project must reference for the typed shapes to mean anything: without the SDK's entities none is emitted.</summary>
    private const string EntitiesName = "ReadyM.SDK.Server.Entities.IEntities";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        // Shapes, structs and enums the listed files declare: this mod's own and those of the mods it uses
        var schema = context.AdditionalTextsProvider
            .Where(static file => DeclaredSchema.Reads(file))
            .Select(static (file, ct) => DeclaredSchema.Read(file, ct));

        // This project's own, from C#: the front end reads each exported [Archetype] and [ArchetypeMixin]
        var shapesHere = context.SyntaxProvider.ForAttributeWithMetadataName(
            CSharpSchemaReader.ArchetypeAttribute, static (node, _) => node is StructDeclarationSyntax,
            static (ctx, ct) => CSharpSchemaReader.Read((INamedTypeSymbol)ctx.TargetSymbol, mixin: false, ct));
        var mixinsHere = context.SyntaxProvider.ForAttributeWithMetadataName(
            CSharpSchemaReader.MixinAttribute, static (node, _) => node is StructDeclarationSyntax,
            static (ctx, ct) => CSharpSchemaReader.Read((INamedTypeSymbol)ctx.TargetSymbol, mixin: true, ct));

        // Methods the mod wants called for an entity made or deleted
        var createHandlers = context.SyntaxProvider.ForAttributeWithMetadataName(
            CSharpSchemaReader.CreateHandlerAttribute, static (node, _) => node is MethodDeclarationSyntax,
            static (ctx, _) => CSharpSchemaReader.ReadHandler((IMethodSymbol)ctx.TargetSymbol, created: true));
        var deleteHandlers = context.SyntaxProvider.ForAttributeWithMetadataName(
            CSharpSchemaReader.DeleteHandlerAttribute, static (node, _) => node is MethodDeclarationSyntax,
            static (ctx, _) => CSharpSchemaReader.ReadHandler((IMethodSymbol)ctx.TargetSymbol, created: false));

        // And those of the C# mods it references with an alias
        var schemasReferenced = context.CompilationProvider.Select(static (c, ct) => ReferencedSchemas.Read(c, ct));

        context.RegisterSourceOutput(
            schema.Collect().Combine(shapesHere.Collect()).Combine(mixinsHere.Collect()).Combine(schemasReferenced)
                .Combine(createHandlers.Collect()).Combine(deleteHandlers.Collect())
                .Combine(context.CompilationProvider.Select(static (c, _) => (Namespace: NamespaceOf(c.AssemblyName), Entities: c.GetTypeByMetadataName(EntitiesName) is not null))),
            static (spc, input) => EmitShapes(
                spc, input.Left.Left.Left.Left.Left.Left, input.Left.Left.Left.Left.Left.Right.AddRange(input.Left.Left.Left.Left.Right), input.Left.Left.Left.Right,
                input.Left.Left.Right.AddRange(input.Left.Right), input.Right.Namespace, input.Right.Entities));

        var exports = context.SyntaxProvider.ForAttributeWithMetadataName(
            AttributeName,
            static (node, _) => node is InterfaceDeclarationSyntax,
            static (ctx, ct) => Build((INamedTypeSymbol)ctx.TargetSymbol, ct));

        // Contracts a Lua file declares, from the .lua files the project lists as AdditionalFiles
        var declared = context.AdditionalTextsProvider
            .Where(static file => file.Path.EndsWith(".lua", System.StringComparison.OrdinalIgnoreCase))
            .Select(static (file, ct) => LuaContracts.Build(file, ct));

        // Exports of the mods this one calls, from the references it gives an extern alias
        var referenced = context.CompilationProvider.Select(static (c, ct) => ReferencedExports.Build(c, ct));

        var all = exports.Collect().Combine(declared.Collect()).Combine(referenced)
            .Combine(context.CompilationProvider.Select(static (c, _) => c.AssemblyName ?? "Generated"));

        context.RegisterSourceOutput(all, static (spc, input) => Emit(
            spc, input.Left.Left.Left.AddRange(input.Left.Left.Right.SelectMany(r => r)).AddRange(input.Left.Right), input.Right));
    }

    private static string NamespaceOf(string? assemblyName) =>
        string.Join(".", (assemblyName ?? "Generated").Split('.').Select(part => System.Text.RegularExpressions.Regex.Replace(part, "[^A-Za-z0-9_]", "_")));

    private static void EmitShapes(
        SourceProductionContext spc, ImmutableArray<DeclaredSchema.File?> files, ImmutableArray<CSharpSchemaReader.Declared?> declared,
        ImmutableArray<SchemaSet> referenced, ImmutableArray<CSharpSchemaReader.Handler> handlers, string ns, bool entities)
    {
        foreach (var diagnostic in handlers.SelectMany(h => h.Problems))
            spc.ReportDiagnostic(diagnostic);

        var read = declared.Where(d => d is not null).Select(d => d!).ToList();
        foreach (var diagnostic in read.SelectMany(d => d.Problems))
            spc.ReportDiagnostic(diagnostic);

        // A declaration with a problem of its own is left out whole: half a shape is no shape
        var here = DeclaredSchema.Merge(read.Where(d => d.Problems.IsEmpty).Select(d => d.Schema));
        var (schema, types, diagnostics) = DeclaredSchema.Resolve(files, here, referenced);
        foreach (var diagnostic in diagnostics)
            spc.ReportDiagnostic(diagnostic);

        // What this assembly declares travels in it: the server reads it before any mod runs, and so does another mod's build
        var names = new HashSet<string>(here.Shapes.Select(s => s.Name).Concat(here.Mixins.Select(m => m.Name)).Concat(here.Structs.Select(s => s.Name)).Concat(here.Enums.Select(e => e.Name)));
        var carried = new SchemaSet(
            [.. schema.Shapes.Where(s => names.Contains(s.Name))], [.. schema.Structs.Where(s => names.Contains(s.Name))], [.. schema.Enums.Where(e => names.Contains(e.Name))])
        {
            Mixins = [.. schema.Mixins.Where(m => names.Contains(m.Name))],
            Extends = schema.Extends,
        };
        if (!carried.IsEmpty)
        {
            var json = ShapeSchemaJson.Write(carried).Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n");
            spc.AddSource("SdkSchema.Declared.g.cs", $"// <auto-generated/> by ReadyM.Abi.Generators.SdkExportGenerator\n[assembly: global::ReadyM.Abi.SdkSchemaAttribute(\"{json}\")]\n");
        }

        if (entities && !schema.IsEmpty)
        {
            var members = read.SelectMany(d => d.Members).ToDictionary(m => (m.Declaration, m.Field), m => m.Member);
            // A handler's shape may be another mod's, named as C# wrote it
            var known = schema.Shapes.Select(s => s.Name).Concat(schema.Mixins.Select(m => m.Name)).ToList();
            var usable = new List<CSharpSchemaReader.Handler>();
            foreach (var handler in handlers.Where(h => h.Problems.IsEmpty).OrderBy(h => h.Class + "." + h.Method, System.StringComparer.Ordinal))
            {
                var shape = DeclaredSchema.Known(handler.Shape, known);
                if (known.Contains(shape))
                    usable.Add(handler with { Shape = shape });
                else
                    spc.ReportDiagnostic(Diagnostic.Create(CSharpDeclaration, Location.None, $"{handler.Class}.{handler.Method}: a handler takes an exported shape or mixin, and {handler.Shape.TrimStart('?')} is neither"));
            }

            spc.AddSource("SdkShapes.g.cs", ShapeEmitter.Emit(ns, schema, types, names, members, usable));
        }
    }

    internal sealed record BuildResult(ExportModel? Model, ImmutableArray<Diagnostic> Diagnostics);

    internal static BuildResult Build(INamedTypeSymbol type, CancellationToken ct)
    {
        var diagnostics = new List<Diagnostic>();
        var fullName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat).Replace("global::", "");
        var location = type.Locations.FirstOrDefault();

        if (type.IsGenericType)
            diagnostics.Add(Diagnostic.Create(UnsupportedType, location, fullName, "type parameters"));

        var methods = new List<ExportMethod>();
        var names = new HashSet<string>();
        foreach (var member in type.GetMembers().OrderBy(m => m.Locations.FirstOrDefault()?.SourceSpan.Start ?? 0))
        {
            ct.ThrowIfCancellationRequested();
            var memberName = $"{fullName}.{member.Name}";
            switch (member)
            {
                case IMethodSymbol { MethodKind: MethodKind.Ordinary } method:
                    if (!names.Add(method.Name))
                    {
                        diagnostics.Add(Diagnostic.Create(Overload, method.Locations.FirstOrDefault(), memberName));
                        continue;
                    }

                    if (BuildMethod(method, fullName, memberName, diagnostics) is { } built)
                        methods.Add(built);
                    break;
                case IMethodSymbol:
                    // property and event accessors: reported with their property or event
                    break;
                case IPropertySymbol:
                    diagnostics.Add(Diagnostic.Create(UnsupportedMember, member.Locations.FirstOrDefault(), memberName, "property"));
                    break;
                case IEventSymbol:
                    diagnostics.Add(Diagnostic.Create(UnsupportedMember, member.Locations.FirstOrDefault(), memberName, "event"));
                    break;
            }
        }

        if (diagnostics.Count > 0)
            return new BuildResult(null, [.. diagnostics]);

        var ns = type.ContainingNamespace.IsGlobalNamespace ? "" : type.ContainingNamespace.ToDisplayString();
        // An internal interface is for the mod-side SDKs alone: exported as any other, with nothing of it visible to a mod
        var model = new ExportModel(ns, type.Name, fullName, Names.Module(type.Name), Names.Camel(type.Name), new EquatableArray<ExportMethod>([.. methods]),
            Internal: type.DeclaredAccessibility != Accessibility.Public);
        return new BuildResult(model, []);
    }

    private static ExportMethod? BuildMethod(IMethodSymbol method, string interfaceFullName, string memberName, List<Diagnostic> diagnostics)
    {
        var location = method.Locations.FirstOrDefault();
        var ok = true;

        if (method.IsGenericMethod)
        {
            diagnostics.Add(Diagnostic.Create(UnsupportedType, location, memberName, "type parameters"));
            ok = false;
        }

        var parameters = new List<ExportParam>();
        foreach (var p in method.Parameters)
        {
            if (p.RefKind != RefKind.None)
            {
                diagnostics.Add(Diagnostic.Create(UnsupportedType, p.Locations.FirstOrDefault() ?? location, memberName, $"a {p.RefKind.ToString().ToLowerInvariant()} parameter"));
                ok = false;
                continue;
            }

            if (ActionKinds(p.Type) is { } fnParams)
            {
                parameters.Add(new ExportParam(p.Name, Kind.Fn, new EquatableArray<Kind>(fnParams)));
                continue;
            }

            if (KindOf(p.Type) is not { } kind || kind == Kind.Void)
            {
                diagnostics.Add(Diagnostic.Create(UnsupportedType, p.Locations.FirstOrDefault() ?? location, memberName, p.Type.ToDisplayString()));
                ok = false;
                continue;
            }

            parameters.Add(new ExportParam(p.Name, kind, new EquatableArray<Kind>([])));
        }

        var ret = method.ReturnsVoid ? Kind.Void : KindOf(method.ReturnType);
        if (ret is null)
        {
            diagnostics.Add(Diagnostic.Create(UnsupportedType, location, memberName, $"{method.ReturnType.ToDisplayString()} as a return type"));
            ok = false;
        }

        if (!ok)
            return null;

        var signature = $"{interfaceFullName}.{method.Name}({string.Join(",", method.Parameters.Select(p => MetadataName(p.Type)))})";
        return new ExportMethod(
            method.Name, Names.Lua(method.Name), FnId.Of(signature), $"{method.ContainingType.Name}_{method.Name}",
            new EquatableArray<ExportParam>([.. parameters]), ret!.Value);
    }

    private static Kind? KindOf(ITypeSymbol type) => type.SpecialType switch
    {
        SpecialType.System_Boolean => Kind.Bool,
        SpecialType.System_Int32 => Kind.I32,
        SpecialType.System_UInt32 => Kind.U32,
        SpecialType.System_Int64 => Kind.I64,
        SpecialType.System_Double => Kind.F64,
        SpecialType.System_String => Kind.Str,
        _ => null,
    };

    // Generic types by their display name, so Action<uint> and Action<int> differ; others as before, which keeps ids stable
    private static string MetadataName(ITypeSymbol type) => type is INamedTypeSymbol { IsGenericType: true }
        ? type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat).Replace("global::", "")
        : $"{type.ContainingNamespace.ToDisplayString()}.{type.MetadataName}";

    /// <summary>The argument kinds of System.Action or System.Action&lt;...&gt; over numbers and bools; null for any other type.</summary>
    private static Kind[]? ActionKinds(ITypeSymbol type)
    {
        if (type is not INamedTypeSymbol { Name: "Action" } named || named.ContainingNamespace.ToDisplayString() != "System")
            return null;

        var kinds = named.TypeArguments.Select(KindOf).ToArray();
        return kinds.All(k => k is { } kind && kind != Kind.Str && kind != Kind.Void) && kinds.Length <= 4
            ? kinds.Select(k => k!.Value).ToArray()
            : null;
    }

    private static void Emit(SourceProductionContext spc, ImmutableArray<BuildResult> results, string assemblyName)
    {
        foreach (var diagnostic in results.SelectMany(r => r.Diagnostics))
            spc.ReportDiagnostic(diagnostic);

        var models = results.Where(r => r.Model is not null).Select(r => r.Model!).OrderBy(m => m.FullName, System.StringComparer.Ordinal).ToList();
        if (models.Count == 0)
            return;

        // C# calls every contract through a proxy; only this assembly's own [SdkExport] ones are implemented here, so only
        // they get dispatch and a schema. The rest, from Lua files and other mods, are declared here as copies.
        var implemented = models.Where(m => m.Declared is null).ToList();
        var declared = models.Where(m => m.Declared is not null).ToList();

        var ns = NamespaceOf(assemblyName);
        spc.AddSource("SdkFn.g.cs", SchemaEmitter.Ids(ns, models));
        spc.AddSource("SdkProxies.g.cs", ProxyEmitter.Emit(ns, models));
        if (implemented.Count > 0)
        {
            spc.AddSource("SdkExports.g.cs", DispatchEmitter.Emit(ns, implemented));
            spc.AddSource("SdkSchema.g.cs", SchemaEmitter.Emit(ns, implemented));
        }

        if (declared.Count > 0)
            spc.AddSource("SdkDeclaredContracts.g.cs", InterfaceEmitter.Emit(declared));
    }
}
