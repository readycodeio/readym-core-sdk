using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ReadyM.Api.Generators.Archetypes;
using ReadyM.Api.Generators.Derive.Cpp;
using static ReadyM.Api.Generators.DeriveCppUtils;

namespace ReadyM.Api.Generators;

/// <summary>Writes the C++ twin of the data of an event that the game takes part in.</summary>
/// <remarks>
/// The struct is whole, where a component gets a base for a struct written by hand: C++ builds an event with designated initializers,
/// which do not reach the members of a base, and an event has no access methods and nothing of its own to add.
/// </remarks>
[Generator]
internal sealed class DeriveCppNativeEventGenerator : IIncrementalGenerator
{
    private const string NativeEventAttribute = "NativeEventAttribute";

    private sealed class EventData(string name, string fullName, string code, ImmutableArray<Diagnostic> errors, Location? location)
    {
        public string Name { get; } = name;
        public string FullName { get; } = fullName;
        public string Code { get; } = code;
        public ImmutableArray<Diagnostic> Errors { get; } = errors;
        public Location? Location { get; } = location;
    }

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var data = DeriveDiscoverUtils.MarkedTypes(context, NativeEventAttribute)
            .Where(static x => x != null)
            .Select(Transform)
            .Collect()
            .SelectMany(static (all, _) => all.GroupBy(x => x.Name).Select(FirstOfTheName));

        context.RegisterSourceOutput(
            data.SelectMany(static (x, _) => x.Errors),
            static (spc, error) => spc.ReportDiagnostic(error));

        DeriveCppFileUtils.RegisterHeaders(context, data.Select(static (x, _) => (x.Name, x.Code)));
    }

    private static EventData Transform(DeriveDiscoverUtils.TargetCandidate? candidate, CancellationToken ct)
    {
        var symbol = candidate!.Symbol;
        var targetInfo = new DeriveTargetInfo(
            isExternal: candidate.IsExternal,
            symbol: symbol,
            name: symbol.Name,
            @namespace: symbol.ContainingNamespace.ToDisplayString(),
            members: [.. FieldsOf(symbol).Where(field => field.AssociatedSymbol is null).Select(field => DeriveUtils.GetMemberInfo(field, []))],
            isNullable: false,
            errors: [],
            requestedDirtyMaskType: null,
            emitDirtyMask: false,
            emitBindDelete: false,
            mapSettings: new DeriveMapSettings(mapFields: true, mapProperties: false, mapPrivate: true, mapPublic: true, mapInternal: true));
        var model = new DeriveTargetModel(targetInfo, DeriveMemberUtils.GetMemberModelList(targetInfo, null), null);

        return new EventData(DeriveUtils.GetGeneratedFileName(symbol), symbol.ToDisplayString(), GenerateCppStruct(symbol, model),
            [.. Validate(symbol, candidate.Context!.Value.SemanticModel.Compilation)], symbol.Locations.FirstOrDefault());
    }

    /// <summary>Every field takes room in C#, whoever may see it.</summary>
    private static List<IFieldSymbol> FieldsOf(INamedTypeSymbol symbol) => [.. symbol.GetMembers().OfType<IFieldSymbol>().Where(field => !field.IsStatic)];

    /// <summary>Two headers of one name cannot both be written, so the others are an error.</summary>
    private static EventData FirstOfTheName(IEnumerable<EventData> sameName)
    {
        var all = sameName.ToList();
        var first = all[0];

        return new EventData(first.Name, first.FullName, first.Code,
            [.. all.SelectMany(x => x.Errors), .. all.Skip(1).Select(other => SameName(other.Location, other.FullName, first.FullName))], first.Location);
    }

    private static Diagnostic SameName(Location? location, string name, string other)
        => GameEventContractGenerator.Error(location, "NEVT038", "Native event data of one name",
            $"'{name}' has the name of '{other}', and C++ has one header and one struct for it. Give it another name.");

    /// <summary>Whether a struct holds a raw entity, itself or in a struct in it.</summary>
    private static bool HoldsEntity(ITypeSymbol type)
        => type is INamedTypeSymbol { TypeKind: TypeKind.Struct, SpecialType: SpecialType.None } named && !SerializationHelper.IsRawEntity(type)
           && FieldsOf(named).Any(field => SerializationHelper.IsRawEntity(field.Type) || HoldsEntity(field.Type));

    /// <summary>The marked structs of this name in the assemblies this one references, which write the same header.</summary>
    private static IEnumerable<INamedTypeSymbol> SameNameElsewhere(INamedTypeSymbol symbol, Compilation compilation)
        => compilation.SourceModule.ReferencedAssemblySymbols
            .Where(assembly => assembly.TypeNames.Contains(symbol.Name))
            .SelectMany(assembly => TypesNamed(symbol.Name, assembly.GlobalNamespace))
            .Where(type => AttributeUtils.HasAttribute(type, NativeEventAttribute));

    private static IEnumerable<INamedTypeSymbol> TypesNamed(string name, INamespaceSymbol place)
        => place.GetTypeMembers(name).Concat(place.GetNamespaceMembers().SelectMany(inner => TypesNamed(name, inner)));

    /// <summary>What C++ would not get as it is, or not at all.</summary>
    private static IEnumerable<Diagnostic> Validate(INamedTypeSymbol symbol, Compilation compilation)
    {
        var name = symbol.ToDisplayString();
        var location = symbol.Locations.FirstOrDefault();
        var fields = FieldsOf(symbol);

        if (AttributeUtils.HasAttribute(symbol, "NativeComponentAttribute"))
            yield return GameEventContractGenerator.Error(location, "NEVT032", "Native event data that is something else",
                $"'{name}' is marked [NativeEvent] and [NativeComponent]. An entity carries a component, and none carries an event. Remove one of the two.");

        if (GameEventContractGenerator.DeclarationOf(symbol) is not null)
            yield return GameEventContractGenerator.Error(location, "NEVT032", "Native event data that is something else",
                $"'{name}' is an event, and [NativeEvent] marks the struct that holds the data of one. Move it to that struct, and name the struct with [ExplicitGameEventData].");

        foreach (var other in SameNameElsewhere(symbol, compilation))
            yield return SameName(location, name, $"{other.ToDisplayString()}' in '{other.ContainingAssembly.Name}");

        foreach (var field in fields)
        {
            var member = field.AssociatedSymbol ?? field;
            var fieldLocation = member.Locations.FirstOrDefault() ?? location;

            if (DeriveLayoutUtils.Of(field.Type) is null)
                yield return GameEventContractGenerator.Error(fieldLocation, "NEVT019", "C++ cannot read the data",
                    $"'{name}.{member.Name}' is '{field.Type.ToDisplayString()}', which C++ cannot read. A field of [NativeEvent] data is a number, an enum, a RawEntity, a byte for a bool, or a struct of those in sequential layout, which a tuple is not.");
            else if (HoldsEntity(field.Type))
                yield return GameEventContractGenerator.Error(fieldLocation, "NEVT019", "C++ cannot read the data",
                    $"'{name}.{member.Name}' is '{field.Type.ToDisplayString()}', which holds a RawEntity. C# aligns one to 8 and C++ to 4, so the two structs would have it at different places. Put the entity in '{symbol.Name}' itself.");
            else if (field.AssociatedSymbol is not null)
                yield return GameEventContractGenerator.Error(fieldLocation, "NEVT031", "C++ would not have the field",
                    $"'{name}.{member.Name}' takes room in the data and is not written to its C++ struct. Declare it as a field.");
        }

        if (fields.All(field => DeriveLayoutUtils.Of(field.Type) is not null) && DeriveLayoutUtils.Of(symbol) is null)
            yield return GameEventContractGenerator.Error(location, "NEVT019", "C++ cannot read the data",
                $"'{name}' has automatic layout, so its fields may be in another order than in C++. Write [StructLayout(LayoutKind.Sequential)].");
    }

    private static string GenerateCppStruct(INamedTypeSymbol symbol, DeriveTargetModel model)
    {
        var name = model.Source.Name;
        var layout = DeriveLayoutUtils.Of(symbol);
        var moduleState = new CppModuleState();

        AddMemberIncludes(moduleState, model.Members);
        moduleState.AddInclude("ECS/Registry/NativeComponentRegistry.h", false);
        moduleState.AddInclude("GameEvents/MappingContext/EventConcepts.h", false);
        moduleState.AddInclude("cstddef", true);
        moduleState.AddInclude("cstdint", true);

        var sb = new StringBuilder();

        sb.AppendLine($$"""
    struct {{name}}
    {
        DEFINE_NATIVE_EVENT({{CppTypeName(symbol)}}, "{{ManagedName(symbol)}}")
{{MappingContext(symbol)}}

""");

        foreach (var member in model.Members)
        {
            foreach (var comment in CommentsOf(member.Source.Symbol))
            {
                sb.AppendLine($"""
        {comment}
""");
            }

            EmitBackingField(sb, member, model, moduleState, AlignmentOf(member.Source.Type));
        }

        sb.AppendLine($$"""
    }; // struct {{name}}

""");

        if (layout is not null)
        {
            sb.AppendLine($"""
    static_assert(sizeof({name}) == {layout.Size});
""");

            foreach (var (field, offset, size) in layout.Fields)
            {
                var member = (field.AssociatedSymbol ?? field).Name;

                sb.AppendLine($"""
    static_assert(offsetof({name}, {member}) == {offset} && sizeof({name}::{member}) == {size});
""");
            }
        }

        return Header(symbol, moduleState, sb.ToString());
    }

    /// <summary>The type as Type.GetType finds it, which is how C++ and C# match.</summary>
    private static string ManagedName(INamedTypeSymbol symbol) => $"{symbol.ToDisplayString()}, {symbol.ContainingAssembly.Name}";

    /// <summary>C++ has a struct for each mapping tag of an event, under the name of the tag without its I.</summary>
    private static string MappingContext(INamedTypeSymbol symbol)
        => PropagationContracts.EventTagsOf(symbol) is { Count: 1 } tags
            ? $"        using MappingContext = RCMod::GameEvents::MappingContext::{PropagationContracts.ShortName(tags[0]).Substring(1)};"
            : $"        #error '{symbol.ToDisplayString()}' has to implement exactly one of the mapping tags of an event.";

    /// <summary>
    /// A struct that C# aligns to 8 says so in C++, where its twin may ask for less, as a RawEntity does: two integers there, and a long
    /// in C#.
    /// </summary>
    private static string AlignmentOf(ITypeSymbol type)
        => type is { TypeKind: TypeKind.Struct, SpecialType: SpecialType.None } && DeriveLayoutUtils.Of(type) is { Alignment: 8 } ? "alignas(8) " : "";

    /// <summary>The // comments above a field, which say to C++ what they say in C#.</summary>
    private static IEnumerable<string> CommentsOf(ISymbol field)
        => field.DeclaringSyntaxReferences
            .Select(reference => reference.GetSyntax().FirstAncestorOrSelf<FieldDeclarationSyntax>())
            .Where(declaration => declaration is not null)
            .SelectMany(declaration => declaration!.GetLeadingTrivia())
            .Where(trivia => trivia.IsKind(SyntaxKind.SingleLineCommentTrivia))
            .Select(trivia => trivia.ToString().TrimEnd());
}
