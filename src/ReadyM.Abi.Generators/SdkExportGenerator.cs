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
        "'{0}' uses {1}, which the host ABI cannot carry: use a number, a bool, a string, an enum, an unmanaged struct, an entity, or an Action of up to 4 of those",
        "ReadyM.Abi", DiagnosticSeverity.Error, isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor Overload = new(
        "RMABI002", "Overloaded method in an exported interface",
        "'{0}' is overloaded: Lua cannot tell overloads apart, so give each a distinct name",
        "ReadyM.Abi", DiagnosticSeverity.Error, isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor UnsupportedMember = new(
        "RMABI003", "Unsupported member in an exported interface",
        "'{0}' is a {1}: an exported interface holds methods, and events that are an Action",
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

        // The structs this project's exported interfaces name: structs of its schema, as an exported shape's are
        var exportStructs = context.SyntaxProvider.ForAttributeWithMetadataName(
            AttributeName, static (node, _) => node is InterfaceDeclarationSyntax,
            static (ctx, ct) => ExportStructs((INamedTypeSymbol)ctx.TargetSymbol, ct));
        var mixinsAndStructs = mixinsHere.Collect().Combine(exportStructs.Collect()).Select(static (pair, _) => pair.Left.AddRange(pair.Right));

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
            schema.Collect().Combine(shapesHere.Collect()).Combine(mixinsAndStructs).Combine(schemasReferenced)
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
                case IEventSymbol declared:
                    if (BuildEvent(declared, fullName, memberName, diagnostics) is { } subscribing)
                        methods.Add(subscribing);
                    break;
            }
        }

        if (diagnostics.Count > 0)
            return new BuildResult(null, [.. diagnostics]);

        if (methods.Any(m => m.Event == "add") && !names.Contains("Off"))
            methods.Add(Off(type, fullName));

        var ns = type.ContainingNamespace.IsGlobalNamespace ? "" : type.ContainingNamespace.ToDisplayString();
        // An internal interface is for the mod-side SDKs alone: exported as any other, with nothing of it visible to a mod
        // The enums it names that live beside it: a caller in another mod has no other way to them
        var enums = type.GetMembers().SelectMany(m => m switch
            {
                IMethodSymbol method => method.Parameters.Select(p => p.Type).Append(method.ReturnType),
                IEventSymbol declared when declared.Type is INamedTypeSymbol action => action.TypeArguments,
                _ => [],
            })
            .SelectMany(t => t is INamedTypeSymbol { Name: "Action" } action ? action.TypeArguments : [t])
            .OfType<INamedTypeSymbol>()
            .Where(t => t.TypeKind == TypeKind.Enum && SymbolEqualityComparer.Default.Equals(t.ContainingAssembly, type.ContainingAssembly))
            .Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default)
            .Select(t => new ExportEnum(FullName(t), new EquatableArray<string>([.. t.GetMembers().OfType<IFieldSymbol>().Where(m => m.HasConstantValue).Select(m => $"{m.Name} = {System.Convert.ToInt64(m.ConstantValue)}")])))
            .OrderBy(e => e.FullName, System.StringComparer.Ordinal).ToArray();

        var model = new ExportModel(ns, type.Name, fullName, Names.Module(type.Name), Names.Camel(type.Name), new EquatableArray<ExportMethod>([.. methods]),
            Internal: type.DeclaredAccessibility != Accessibility.Public) { Enums = new EquatableArray<ExportEnum>(enums) };
        return new BuildResult(model, []);
    }

    /// <summary>
    /// The structs an exported interface names, as structs of the schema: every field a number, a bool, an enum, an
    /// inline string, a core vector or another such struct, in declared order, which the one layout rule then lays out
    /// as the runtime does. They travel in the assembly's schema, so Lua reads one by its members and a C# mod of
    /// another assembly is given its type. A struct that cannot be said is a build error naming the field.
    /// </summary>
    internal static CSharpSchemaReader.Declared? ExportStructs(INamedTypeSymbol exported, CancellationToken ct)
    {
        var structs = new Dictionary<string, StructSchema>();
        var describing = new HashSet<string>();
        var problems = new List<Diagnostic>();
        var location = exported.Locations.FirstOrDefault();

        ShapeField? Field(string name, ITypeSymbol type, string owner)
        {
            switch (type.SpecialType)
            {
                case SpecialType.System_Boolean: return new ShapeField(name, ShapeKind.Bool);
                case SpecialType.System_SByte: return new ShapeField(name, ShapeKind.I8);
                case SpecialType.System_Byte: return new ShapeField(name, ShapeKind.U8);
                case SpecialType.System_Int16: return new ShapeField(name, ShapeKind.I16);
                case SpecialType.System_UInt16: return new ShapeField(name, ShapeKind.U16);
                case SpecialType.System_Int32: return new ShapeField(name, ShapeKind.I32);
                case SpecialType.System_UInt32: return new ShapeField(name, ShapeKind.U32);
                case SpecialType.System_Int64: return new ShapeField(name, ShapeKind.I64);
                case SpecialType.System_UInt64: return new ShapeField(name, ShapeKind.U64);
                case SpecialType.System_Single: return new ShapeField(name, ShapeKind.F32);
                case SpecialType.System_Double: return new ShapeField(name, ShapeKind.F64);
            }

            if (type is INamedTypeSymbol { TypeKind: TypeKind.Enum, EnumUnderlyingType.SpecialType: SpecialType.System_Int32 })
                return new ShapeField(name, ShapeKind.I32);

            var full = FullName(type);
            switch (StructName(type, full))
            {
                case "u16": return new ShapeField(name, ShapeKind.U16);
                case "i32:2": return new ShapeField(name, ShapeKind.I32) { Bias = 2 };
                case "str64": return new ShapeField(name, ShapeKind.Str64);
                case "str256": return new ShapeField(name, ShapeKind.Str256);
                case "guid": return null;
                case var core when core != full: return new ShapeField(name, ShapeKind.Named, core);
            }

            // Any other type of the language itself, a char or a decimal, is nothing the schema says
            return type is INamedTypeSymbol { TypeKind: TypeKind.Struct, IsUnmanagedType: true, SpecialType: SpecialType.None } inner && Describe(inner)
                ? new ShapeField(name, ShapeKind.Named, full) : null;
        }

        bool Describe(INamedTypeSymbol type)
        {
            var full = FullName(type);
            if (structs.ContainsKey(full))
                return true;
            if (!describing.Add(full))
                return false;   // a struct that holds itself

            // A layout the author fixed by hand is not the one rule's
            if (type.GetAttributes().Any(a => a.AttributeClass?.Name == "StructLayoutAttribute"
                    && (a.ConstructorArguments.FirstOrDefault().Value is int kind && kind != 0 || a.NamedArguments.Any(n => n.Key is "Pack" or "Size"))))
            {
                problems.Add(Diagnostic.Create(UnsupportedType, location, FullName(exported), $"{full}, a struct with a layout of its own"));
                return false;
            }

            var fields = new List<ShapeField>();
            foreach (var member in type.GetMembers().OfType<IFieldSymbol>().Where(f => !f.IsStatic && !f.IsConst))
            {
                var name = Names.Snake((member.AssociatedSymbol?.Name ?? member.Name).TrimStart('_') is { Length: > 0 } bare ? char.ToUpperInvariant(bare[0]) + bare.Substring(1) : member.Name);
                if (member.IsFixedSizeBuffer || Field(name, member.Type, full) is not { } field)
                {
                    problems.Add(Diagnostic.Create(UnsupportedType, location, FullName(exported),
                        $"{full}, whose field {member.AssociatedSymbol?.Name ?? member.Name} is a {member.Type.ToDisplayString()}: a struct crosses when every field is a number, a bool, an enum of int, an inline string or such a struct"));
                    return false;
                }

                fields.Add(field);
            }

            structs[full] = new StructSchema(full, fields, 0);
            return true;
        }

        IEnumerable<ITypeSymbol> Unwrapped(ITypeSymbol type) => type is INamedTypeSymbol { Name: "Action" } action ? action.TypeArguments : [type];
        foreach (var named in exported.GetMembers().SelectMany(m => m switch
                     {
                         IMethodSymbol { MethodKind: MethodKind.Ordinary } method => method.Parameters.Select(p => p.Type).Append(method.ReturnType),
                         IEventSymbol declared => [declared.Type],
                         _ => [],
                     }).SelectMany(Unwrapped).OfType<INamedTypeSymbol>())
        {
            ct.ThrowIfCancellationRequested();
            var full = FullName(named);
            if (named is { TypeKind: TypeKind.Struct, IsUnmanagedType: true, SpecialType: SpecialType.None } && StructName(named, full) == full && !named.AllInterfaces.Any(i => i.ToDisplayString() == Full))
                Describe(named);
        }

        return structs.Count == 0 && problems.Count == 0
            ? null
            : new CSharpSchemaReader.Declared(new SchemaSet([], [.. structs.Values.OrderBy(s => s.Name, System.StringComparer.Ordinal)], []), [.. problems], []);
    }

    private const string Full = "ReadyM.SDK.Archetypes.IArchetypeQueryable";

    private static string FullName(ITypeSymbol type) => type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat.WithMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.None)).Replace("global::", "");

    // An event of the interface as the two calls it is across the ABI: subscribing, which gives an id, and Off, which
    // ends any subscription of the interface by its id
    private static ExportMethod? BuildEvent(IEventSymbol declared, string interfaceFullName, string memberName, List<Diagnostic> diagnostics)
    {
        if (ActionTypes(declared.Type) is not { } arguments)
        {
            diagnostics.Add(Diagnostic.Create(UnsupportedMember, declared.Locations.FirstOrDefault(), memberName, $"event of type {declared.Type.ToDisplayString()}: an exported event is an Action of up to 4 values that can cross"));
            return null;
        }

        return new ExportMethod(
            declared.Name, Names.Lua(declared.Name), FnId.Of($"{interfaceFullName}.add_{declared.Name}({MetadataName(declared.Type.WithNullableAnnotation(NullableAnnotation.NotAnnotated))})"),
            $"{declared.ContainingType.Name}_{declared.Name}",
            new EquatableArray<ExportParam>([new ExportParam("handler", Kind.Fn, new EquatableArray<ExportType>(arguments))]), Kind.I32, Event: "add");
    }

    private static ExportMethod Off(INamedTypeSymbol type, string interfaceFullName) => new(
        "Off", "off", FnId.Of($"{interfaceFullName}.Off(System.Int32)"), $"{type.Name}_Off",
        new EquatableArray<ExportParam>([new ExportParam("subscription", Kind.I32, new EquatableArray<ExportType>([]))]), Kind.Void, Event: "off");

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
        ExportType? found = null;
        var foundName = "";
        foreach (var p in method.Parameters)
        {
            // The try pattern: a bool, and what was found as the last, out, parameter
            if (p.RefKind == RefKind.Out && p.Ordinal == method.Parameters.Length - 1 && method.ReturnType.SpecialType == SpecialType.System_Boolean && TypeOf(p.Type) is { } tried)
            {
                found = tried;
                foundName = p.Name;
                continue;
            }

            if (p.RefKind != RefKind.None)
            {
                diagnostics.Add(Diagnostic.Create(UnsupportedType, p.Locations.FirstOrDefault() ?? location, memberName, $"a {p.RefKind.ToString().ToLowerInvariant()} parameter"));
                ok = false;
                continue;
            }

            if (ActionTypes(p.Type) is { } fnParams)
            {
                parameters.Add(new ExportParam(p.Name, Kind.Fn, new EquatableArray<ExportType>(fnParams)));
                continue;
            }

            if (TypeOf(p.Type) is { } type)
            {
                parameters.Add(new ExportParam(p.Name, type, new EquatableArray<ExportType>([])));
                continue;
            }

            // A record of options crosses as its properties, each a value of its own, in declared order. A property
            // that cannot cross is left at what the record gives it
            if (p.Type is INamedTypeSymbol { TypeKind: TypeKind.Class, IsAbstract: false, IsRecord: true } record && record.InstanceConstructors.Any(c => c.Parameters.Length == 0 && c.DeclaredAccessibility == Accessibility.Public))
            {
                var properties = record.GetMembers().OfType<IPropertySymbol>()
                    .Where(m => m is { IsStatic: false, DeclaredAccessibility: Accessibility.Public, SetMethod.DeclaredAccessibility: Accessibility.Public } && TypeOf(m.Type) is not null)
                    .OrderBy(m => m.Locations.FirstOrDefault()?.SourceSpan.Start ?? 0).ToList();
                if (properties.Count > 0)
                {
                    parameters.AddRange(properties.Select(m => new ExportParam(
                        m.Name, TypeOf(m.Type)!, new EquatableArray<ExportType>([]), p.Name, FullName(record), m.Type.NullableAnnotation == NullableAnnotation.Annotated)));
                    continue;
                }
            }

            diagnostics.Add(Diagnostic.Create(UnsupportedType, p.Locations.FirstOrDefault() ?? location, memberName, p.Type.ToDisplayString()));
            ok = false;
        }

        ExportType? ret = method.ReturnsVoid ? Kind.Void : TypeOf(method.ReturnType);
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
            new EquatableArray<ExportParam>([.. parameters]), ret!, Out: found, OutName: foundName);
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

    /// <summary>
    /// What can cross: the kinds with a value of their own, an enum as its number, an entity as its identity, and any
    /// unmanaged struct as its bytes, which are the bytes it is as a field of a component. Null for anything else.
    /// </summary>
    private static ExportType? TypeOf(ITypeSymbol type)
    {
        if (KindOf(type) is { } kind)
            return kind;

        var full = FullName(type);
        if (type.TypeKind == TypeKind.Enum)
            return new ExportType(Kind.Enum, full, "i32");

        if (full == "ReadyM.SDK.Entities.EntityHandle")
            return new ExportType(Kind.Entity, full, "entity");

        if (type is INamedTypeSymbol { TypeKind: TypeKind.Struct } shape && shape.AllInterfaces.Any(i => i.ToDisplayString() == Full))
            return new ExportType(Kind.Entity, full, "entity:" + ShapeName(shape, full));

        return type is { TypeKind: TypeKind.Struct, IsUnmanagedType: true } ? new ExportType(Kind.Bytes, full, "bytes:" + StructName(type, full)) : null;
    }

    // A shape by the name SDK 2.0 mods know it by: a declared one's own, and the host's own shapes under ReadyM
    private static string ShapeName(INamedTypeSymbol shape, string full)
    {
        var declared = shape.GetAttributes().FirstOrDefault(a => a.AttributeClass?.Name == "DeclaredShapeAttribute")?.ConstructorArguments.FirstOrDefault().Value as string;
        return declared ?? (full.StartsWith("ReadyM.SDK.Archetypes.Core.", System.StringComparison.Ordinal) ? CoreSchema.Prefix + shape.Name : full);
    }

    // What a struct's bytes are to a runtime with no C#: one value, for the few types the core wraps one in; the
    // schema's name of a struct of several; otherwise the type's own name, which a mod's schema may declare
    private static string StructName(ITypeSymbol type, string full)
    {
        switch (type.SpecialType)
        {
            case SpecialType.System_SByte: return "i8";
            case SpecialType.System_Byte: return "u8";
            case SpecialType.System_Int16: return "i16";
            case SpecialType.System_UInt16: return "u16";
            case SpecialType.System_UInt64: return "u64";
            case SpecialType.System_Single: return "f32";
        }

        return full switch
        {
            "ReadyM.Api.Idents.PlayerId" => "u16",
            "ReadyM.Api.Idents.DimensionId" => "i32:2",
            "ReadyM.Api.Idents.AreaId" or "ReadyM.Api.Idents.CellId" or "ReadyM.Abi.InlineString256" => "str256",
            "ReadyM.Abi.InlineString64" => "str64",
            "ReadyM.Api.Idents.FullAreaId" => "ReadyM.FullAreaId",
            "ReadyM.Api.Idents.FullCellId" => "ReadyM.FullCellId",
            "System.Guid" => "guid",
            "System.Numerics.Vector2" => CoreSchema.Vector2,
            "System.Numerics.Vector3" => CoreSchema.Vector3,
            "System.Numerics.Quaternion" => CoreSchema.Quaternion,
            _ => full,
        };
    }

    // Generic types by their display name, so Action<uint> and Action<int> differ; others as before, which keeps ids stable
    private static string MetadataName(ITypeSymbol type) => type is INamedTypeSymbol { IsGenericType: true }
        ? type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat).Replace("global::", "")
        : $"{type.ContainingNamespace.ToDisplayString()}.{type.MetadataName}";

    /// <summary>The argument types of System.Action or System.Action&lt;...&gt; over up to 4 values that can cross; null for any other type.</summary>
    private static ExportType[]? ActionTypes(ITypeSymbol type)
    {
        if (type is not INamedTypeSymbol { Name: "Action" } named || named.ContainingNamespace.ToDisplayString() != "System")
            return null;

        var types = named.TypeArguments.Select(TypeOf).ToArray();
        return types.All(t => t is not null) && types.Length <= 4 ? types.Select(t => t!).ToArray() : null;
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
