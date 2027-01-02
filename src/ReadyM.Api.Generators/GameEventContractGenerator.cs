using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ReadyM.Api.Generators.Archetypes;

namespace ReadyM.Api.Generators;

/// <summary>
/// Emits each <c>[GameEvent]</c> struct's data, unless it names a struct that exists, and the members over it. An event that is sent also
/// gets its serialization and contract, a wire code from the server-directed space in the assembly's manifest, and a place in the
/// declarations the SDK runs.
/// </summary>
[Generator]
internal class GameEventContractGenerator : IIncrementalGenerator
{
    private const string ManifestClassName = "NetworkedEventManifest";
    private const string NetworkedEventInterface = "global::ReadyM.SDK.Events.INetworkedEvent";
    private const string GameEventInterface = "global::ReadyM.SDK.Events.IGameEvent";
    private const string GameEventAttribute = "ReadyM.SDK.Attributes.GameEventAttribute";
    private const string NetworkedEventAttribute = "ReadyM.SDK.Attributes.NetworkedEventAttribute";
    private const string ExplicitDataAttribute = "ReadyM.SDK.Attributes.ExplicitGameEventDataAttribute";
    private const string NativeEventAttribute = "ReadyM.Api.Attributes.NativeEventAttribute";
    private const string AttributesNamespace = "global::ReadyM.SDK.Attributes";
    private const string ContractInterface = "global::ReadyM.SDK.Events.INetworkedEventContract";
    private const string EntityReader = "global::ReadyM.SDK.Events.INetworkedEventEntityReader";
    private const string Registry = "global::ReadyM.SDK.Events.INetworkedEventRegistry";
    private const string EntityHandle = "global::ReadyM.SDK.Entities.EntityHandle";
    private const string FullAreaId = "global::ReadyM.Api.Idents.FullAreaId";
    private const string FullCellId = "global::ReadyM.Api.Idents.FullCellId";
    private const string AreaShape = "global::ReadyM.SDK.Archetypes.Core.Area";
    private const string CellShape = "global::ReadyM.SDK.Archetypes.Core.Cell";

    private const string VectorSerialization = "global::ReadyM.Api.Multiplayer.Extensions.VectorSerializationExtensions";

    private const string EditorBrowsable =
        "global::System.ComponentModel.EditorBrowsable("
        + "global::System.ComponentModel.EditorBrowsableState.Never)";

    /// <summary>A member's type as its declaration wrote it, which the implementing part has to repeat.</summary>
    private static readonly SymbolDisplayFormat AsDeclared = SymbolDisplayFormat.FullyQualifiedFormat
        .AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var events = context.SyntaxProvider
            .CreateSyntaxProvider(Predicate, Transform)
            .Where(e => e is not null)
            .Collect();

        context.RegisterSourceOutput(events, GenerateSources);
    }

    private static bool Predicate(SyntaxNode node, CancellationToken _)
        => node is StructDeclarationSyntax { AttributeLists.Count: > 0 } or RecordDeclarationSyntax { AttributeLists.Count: > 0 };

    private static DeclaredEvent? Transform(GeneratorSyntaxContext context, CancellationToken _)
    {
        if (context.SemanticModel.GetDeclaredSymbol(context.Node) is not INamedTypeSymbol symbol)
            return null;

        return DeclarationOf(symbol) is { } declaration ? new DeclaredEvent(symbol, declaration, context.SemanticModel.Compilation) : null;
    }

    /// <summary>The attribute that declares a struct as an event: its <c>[GameEvent]</c>, or the obsolete <c>[NetworkedEvent]</c>.</summary>
    internal static AttributeData? DeclarationOf(INamedTypeSymbol symbol)
        => AttributeOf(symbol, GameEventAttribute) ?? AttributeOf(symbol, NetworkedEventAttribute);

    private static AttributeData? AttributeOf(INamedTypeSymbol symbol, string attribute)
        => symbol.GetAttributes().FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == attribute);

    private static void GenerateSources(
        SourceProductionContext context, ImmutableArray<DeclaredEvent?> declarations)
    {
        // Every part of a struct that has an attribute is found, and each says what the whole struct is
        var events = declarations.Where(e => e is not null).Select(e => e!)
            .GroupBy(e => e.Symbol, SymbolEqualityComparer.Default).Select(parts => parts.First())
            .OrderBy(e => e.Symbol.Name, System.StringComparer.Ordinal)
            .ToList();

        if (events.Count == 0)
            return;

        var checkedEvents = new List<(DeclaredEvent Declared, bool DataFits)>();
        var sendable = new List<DeclaredEvent>();

        // A local event has nothing to be sent with. One that cannot be sent gets no more than that either, rather than taking the
        // rest with it: its error fails the build, and this keeps that error the only one the mod author sees.
        foreach (var declared in events)
        {
            if (declared.Symbol.ContainingType is { } outer)
            {
                Report(context, declared.Symbol.Locations.FirstOrDefault(), "NEVT030", "Nested event",
                    $"'{declared.Symbol.Name}' is declared inside '{outer.Name}', where nothing is generated for it. Declare it directly in a namespace.");

                continue;
            }

            if (declared.Symbol.IsRecord)
            {
                Report(context, declared.Symbol.Locations.FirstOrDefault(), "NEVT035", "Event is a record",
                    $"'{declared.Symbol.Name}' is a record, and nothing is generated for one. Declare it as a partial struct.");

                continue;
            }

            var dataFits = ValidateData(context, declared);
            var isSendable = Validate(context, declared) && dataFits;

            // A local event has no wire code
            if (!declared.IsLocal && events.FirstOrDefault(e => e != declared && !e.IsLocal && e.Symbol.Name == declared.Symbol.Name) is { } other)
            {
                Report(context, declared.Symbol.Locations.FirstOrDefault(), "NEVT036", "Two events of one name",
                    $"'{declared.Symbol.ToDisplayString()}' and '{other.Symbol.ToDisplayString()}' have the same name, and an event's wire code is named after it. Rename one of them.");

                isSendable = false;
            }

            checkedEvents.Add((declared, dataFits));

            if (isSendable)
                sendable.Add(declared);
        }

        // The events may be in several namespaces, and their codes are all in the one of the first
        var manifestNamespace = sendable.FirstOrDefault()?.Symbol.ContainingNamespace.ToDisplayString();

        foreach (var (declared, dataFits) in checkedEvents)
            EmitEvent(context, declared, $"global::{manifestNamespace}.{ManifestClassName}", sendable.Contains(declared), dataFits);

        if (sendable.Count != 0)
            EmitManifest(context, manifestNamespace!, sendable[0].Symbol.ContainingAssembly.Name, sendable);

        var registered = checkedEvents.Select(e => e.Declared).Where(e => e.IsLocal || sendable.Contains(e)).ToList();
        if (registered.Count != 0)
            EmitDeclarations(context, registered);
    }

    /// <returns>Whether every member has its place in the data: false when the event names data that cannot hold one.</returns>
    private static bool ValidateData(SourceProductionContext context, DeclaredEvent declared)
    {
        if (declared.ExplicitData is not { } data)
            return true;

        var location = declared.Symbol.Locations.FirstOrDefault();

        if (data.TypeKind != TypeKind.Struct)
        {
            Report(context, location, "NEVT018", "Explicit data does not hold the event",
                $"'{data.ToDisplayString()}' cannot be the data of '{declared.Symbol.Name}': it is not a struct.");

            return false;
        }

        var fits = true;

        // Under [GameEvent] such a member is an error of its own
        foreach (var member in declared.Members.Where(member => declared.IsObsolete && !declared.DataMembers.Contains(member) && IsStored(member)))
        {
            Report(context, member.Locations.FirstOrDefault() ?? location, "NEVT018", "Explicit data does not hold the event",
                $"'{declared.Symbol.Name}.{member.Name}' is not partial, so '{data.ToDisplayString()}' would not hold its value. Declare it as a partial property.");

            fits = false;
        }

        foreach (var member in declared.MembersWithoutField)
        {
            var stored = StoredType(member.Type, SymbolDisplayFormat.FullyQualifiedFormat);

            Report(context, member.Locations.FirstOrDefault() ?? location, "NEVT018", "Explicit data does not hold the event",
                $"'{declared.Symbol.Name}.{member.Name}' is stored in '{data.ToDisplayString()}', which has no writable field '{member.Name}' of type '{stored.Replace("global::", "")}'.");

            fits = false;
        }

        return fits;
    }

    /// <summary>Whether hand-written data has a field this assembly can write the member to.</summary>
    private static bool HasField(INamedTypeSymbol data, IPropertySymbol member, Compilation compilation)
        => AccessorModel.Target(data, member) is IFieldSymbol { IsReadOnly: false } field
           && compilation.IsSymbolAccessibleWithin(field, compilation.Assembly)
           && field.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)
           == StoredType(member.Type, SymbolDisplayFormat.FullyQualifiedFormat);

    /// <summary>The type a member is stored as: an entity raw, and a bool as a byte, whose size is the same in every language.</summary>
    private static string StoredType(ITypeSymbol type, SymbolDisplayFormat format)
    {
        if (RpcEntityParams.IsShape(type, out _, out _))
            return ArchetypeNames.RawEntity;

        return type.SpecialType == SpecialType.System_Boolean ? "byte" : type.ToDisplayString(format);
    }

    /// <returns>Whether what sends the event can be generated: false for a local one, or an incomplete declaration or a member that cannot be serialized.</returns>
    private static bool Validate(SourceProductionContext context, DeclaredEvent declared)
    {
        // Without its arguments the attribute does not compile, which is the one error to see
        if (!declared.HasArguments)
            return false;

        var sendable = true;

        var location = declared.Symbol.Locations.FirstOrDefault();

        if (AttributeOf(declared.Symbol, GameEventAttribute) is not null && AttributeOf(declared.Symbol, NetworkedEventAttribute) is not null)
            Report(context, location, "NEVT024", "Declared twice",
                $"'{declared.Symbol.Name}' has both [GameEvent] and [NetworkedEvent], which declare the same thing. Remove [NetworkedEvent].");

        if (declared.Replication is not (null or Replication.None) && declared.Scope is null)
            Report(context, location, "NEVT022", "No Scope",
                $"'{declared.Symbol.Name}' says {declared.StatedReplication} and states no Scope. Add Scope = EventScope.<who receives it>.");

        if (declared.IsLocal && declared.StatedForSending is { Count: > 0 } sending)
            Report(context, location, "NEVT022", "Local event",
                $"'{declared.Symbol.Name}' says Replication.None, so it is not sent, and {string.Join(", ", sending.Take(sending.Count - 1))}{(sending.Count > 1 ? " and " : "")}{sending.Last()} mean{(sending.Count > 1 ? "" : "s")} nothing on it. Remove {(sending.Count > 1 ? "them" : "it")}, or state another Replication to send the event.");

        if (declared.Replication is null)
            Report(context, location, "NEVT016", "Replication value is not supported on an event",
                $"'{declared.Symbol.Name}' says {declared.StatedReplication}, which names nobody who may raise it. Write Replication.Anyone, ServerAuthoritative, OwnershipBased or MasterClientBased, or None for a local event.");

        foreach (var property in declared.Symbol.GetMembers().OfType<IPropertySymbol>())
        {
            if (declared.IsObsolete || property.IsStatic || !IsStored(property))
                continue;

            Report(context, property.Locations.FirstOrDefault() ?? location, "NEVT017", "Member is not partial",
                $"'{declared.Symbol.Name}.{property.Name}' is not partial, so its value would stay out of the event's data{(declared.IsLocal ? "" : " and would not be sent")}. Declare it as a partial property with {{ get; set; }}.");

            sendable = false;
        }

        // Only a member can say what the event is about or where it goes
        foreach (var property in declared.Symbol.GetMembers().OfType<IPropertySymbol>())
        {
            // A stored one is the error above, and a partial one without a setter does not compile
            if (declared.Members.Contains(property) || property.IsPartialDefinition || !declared.IsObsolete && IsStored(property))
                continue;

            foreach (var mark in DeclaredEvent.Marks.Where(mark => DeclaredEvent.IsMarked(property, mark)))
                Report(context, property.Locations.FirstOrDefault() ?? location, "NEVT037", "Marked property is not part of the event",
                    $"'{declared.Symbol.Name}.{property.Name}' is marked [{mark}] and is not one of the event's members, so the mark says nothing. Mark a partial property with {{ get; set; }}.");
        }

        // The rest of the checks ask what these say, and which members are marked
        if (declared.Replication is null || declared.Scope is null && !declared.IsLocal || !sendable)
            return false;

        ValidateNative(context, declared);

        if (declared.Subjects.Count > 1)
            Report(context, location, "NEVT005", "Two subjects",
                $"'{declared.Symbol.Name}' marks {declared.Subjects.Count} members [Subject]. An event is about one entity.");

        foreach (var mark in DeclaredEvent.Marks.Where(mark => mark != "Subject"))
        {
            var marked = declared.Members.Count(member => DeclaredEvent.IsMarked(member, mark));

            if (marked > 1)
                Report(context, location, "NEVT005", $"Two [{mark}] members",
                    $"'{declared.Symbol.Name}' marks {marked} members [{mark}]. Only one can be it.");
        }

        // What a Scope asks for is not asked of a local event, where the Scope itself is the error
        if (!declared.IsLocal && declared.Scope == EventScope.Single && declared.Target is null)
            Report(context, location, "NEVT001", "Missing [Target]",
                $"'{declared.Symbol.Name}' is EventScope.Single, so one member must be marked [Target] to say which player it goes to.");

        if (!declared.IsLocal && declared.Scope != EventScope.Single && declared.Target is not null)
            Report(context, location, "NEVT002", "Unused [Target]",
                $"'{declared.Symbol.Name}' is EventScope.{declared.Scope}, which goes to an audience rather than one player, so [Target] means nothing on it.");

        if (!declared.IsLocal && declared.Subjects.Count == 0
            && (declared.Scope == EventScope.Area && declared.AreaMember is null || declared.Scope == EventScope.Cell && declared.CellMember is null))
            Report(context, location, "NEVT003", "No audience",
                $"'{declared.Symbol.Name}' is EventScope.{declared.Scope} with no [Subject] to take its audience from. Mark a subject, or an [{declared.Scope}] member naming it.");

        if (declared.Replication == Replication.MasterClientBased)
        {
            // The obsolete policies say which of the two places they check
            var (place, named) = declared.StatedReplication switch
            {
                "Policy.AreaMaster" => ("[Area]", declared.AreaMember is not null),
                "Policy.CellMaster" => ("[Cell]", declared.CellMember is not null),
                _ => ("[Area] or [Cell]", declared.AreaMember is not null || declared.CellMember is not null)
            };

            if (!named)
                Report(context, location, "NEVT007", "No area or cell to check",
                    $"'{declared.Symbol.Name}' says {declared.StatedReplication}, which checks who is master of the place the event is in, so one member must be marked {place} to name it. The sender is not named: the server already knows who sent it.");
            else if (declared.AreaMember is not null && declared.CellMember is not null)
                Report(context, location, "NEVT007", "Two places to check",
                    $"'{declared.Symbol.Name}' says {declared.StatedReplication}, which checks the master of one place, and it names both an [Area] and a [Cell]. Mark only the one whose master may raise it.");
        }

        if (declared.AreaMember is { } area && PlaceMemberKindOf(area.Type, FullAreaId, AreaShape) is null)
            Report(context, area.Locations.FirstOrDefault() ?? location, "NEVT009", "Not a place",
                $"'{declared.Symbol.Name}.{area.Name}' is marked [Area] but is '{area.Type.ToDisplayString()}'. An area is named by a FullAreaId, or by an Area, which may be absent.");

        if (declared.CellMember is { } cell && PlaceMemberKindOf(cell.Type, FullCellId, CellShape) is null)
            Report(context, cell.Locations.FirstOrDefault() ?? location, "NEVT009", "Not a place",
                $"'{declared.Symbol.Name}.{cell.Name}' is marked [Cell] but is '{cell.Type.ToDisplayString()}'. A cell is named by a FullCellId, or by a Cell, which may be absent.");

        if (declared.Replication == Replication.OwnershipBased && declared.Subjects.Count == 0)
            Report(context, location, "NEVT004", "No subject to check",
                $"'{declared.Symbol.Name}' says {declared.StatedReplication}, which checks the subject, so one member must be marked [Subject].");

        // Only properties are taken, so a field would arrive as its default on every other side and never reach C++
        foreach (var field in declared.Symbol.GetMembers().OfType<IFieldSymbol>())
        {
            if (declared.IsLocal && !declared.IsNative || field.IsStatic || field.IsConst || field.IsImplicitlyDeclared)
                continue;

            var property = declared.IsObsolete ? "" : "partial ";

            Report(context, field.Locations.FirstOrDefault() ?? location, "NEVT015", "Field is not part of the event",
                $"'{declared.Symbol.Name}.{field.Name}' is a field, and only an event's {property}properties {(declared.IsLocal ? "reach C++" : "are sent")}. Declare it as a {property}property with {{ get; set; }}.");

            sendable = false;
        }

        if (declared.IsLocal)
            return false;

        foreach (var member in declared.Members)
        {
            if (RpcEntityParams.IsShape(member.Type, out var shape, out _))
            {
                if (!RpcEntityParams.CanBeOnTheNetwork(shape))
                    Report(context, member.Locations.FirstOrDefault() ?? location, "NEVT006", "Shape cannot travel",
                        $"'{declared.Symbol.Name}.{member.Name}' is '{shape.Name}', whose entities never have a network id, so it cannot be sent.");
            }
            else if (!IsSerializable(member.Type))
            {
                Report(context, member.Locations.FirstOrDefault() ?? location, "NEVT014", "Member cannot travel",
                    $"'{declared.Symbol.Name}.{member.Name}' is '{member.Type.ToDisplayString()}', which an event has no way to send. A member is a primitive, an enum, a System.Numerics vector, an id, an INetworkSerializable, or a shape.");

                sendable = false;
            }
        }

        return sendable;
    }

    /// <summary>Reports which way the event goes when the declaration does not allow it, and what C++ cannot read.</summary>
    private static void ValidateNative(SourceProductionContext context, DeclaredEvent declared)
    {
        var name = declared.Symbol.Name;
        var location = declared.Symbol.Locations.FirstOrDefault();

        if (!declared.IsNative)
        {
            // A tag says how C++ and the ECS hand the event to each other
            if (declared.ExplicitData is { } unmarked && PropagationContracts.EventTagsOf(unmarked) is { Count: > 0 } meant)
                Report(context, location, "NEVT023", "Data of the game is not native",
                    $"'{unmarked.ToDisplayString()}' implements {string.Join(" and ", meant.Select(PropagationContracts.ShortName))}, which says how '{name}' goes between the game and the ECS, and has no [NativeEvent], so C++ has no struct for it. Add [NativeEvent], or remove the interface.");
            else if (declared.StatedPropagation is not null)
                Report(context, location, "NEVT027", "Propagation of an event the game takes no part in",
                    $"'{name}' says {declared.StatedPropagation}, which is about the game, and has no data that C++ reads. Name a [NativeEvent] struct with [ExplicitGameEventData], or remove the Propagation.");

            return;
        }

        var goes = ValidatePropagation(context, declared);

        if (goes == Propagation.OwnershipBased && declared.Subjects.FirstOrDefault() is { } subject)
        {
            if (!RpcEntityParams.IsShape(subject.Type, out _, out var optional))
                Report(context, subject.Locations.FirstOrDefault() ?? location, "NEVT004", "No subject to check",
                    $"'{name}.{subject.Name}' is marked [Subject] but is '{subject.Type.ToDisplayString()}', which has no owner whose game could report the event. Mark a member that is an entity.");
            else if (optional)
                Report(context, subject.Locations.FirstOrDefault() ?? location, "NEVT019", "C++ cannot read the member",
                    $"'{name}.{subject.Name}' is the [Subject] whose owner's game reports the event, so it may not be null. Declare it without the ?.");
        }

        // Under Replication.OwnershipBased the missing subject is reported with the replication
        if (goes == Propagation.OwnershipBased && declared.IsLocal && declared.Subjects.Count == 0)
            Report(context, location, "NEVT004", "No subject to check",
                $"'{name}' says {declared.StatedPropagation}, where the game of the subject's owner reports the event, so one member must be marked [Subject].");

        var data = declared.ExplicitData!;

        if (goes is { } propagation)
        {
            var tag = PropagationContracts.Of(propagation);
            var tags = PropagationContracts.EventTagsOf(data);

            if (tags.Count != 1 || tags[0] != tag)
                Report(context, location, "NEVT029", "The data goes another way",
                    $"'{name}' goes Propagation.{propagation}, so '{data.ToDisplayString()}' has to implement {PropagationContracts.ShortName(tag)}{(tags.Count == 0 ? "" : $", and not {string.Join(" and ", tags.Where(t => t != tag).Select(PropagationContracts.ShortName))}")}.");
        }
    }

    /// <returns>Which way the event goes, or null when that is an error.</returns>
    private static Propagation? ValidatePropagation(SourceProductionContext context, DeclaredEvent declared)
    {
        var name = declared.Symbol.Name;
        var location = declared.Symbol.Locations.FirstOrDefault();

        if (declared.Replication == Replication.MasterClientBased)
        {
            Report(context, location, "NEVT026", "Native event of a master client",
                $"'{name}' says {declared.StatedReplication}, and no Propagation asks for the master of an area or a cell. Remove [NativeEvent] from its data, and raise the networked event from a local event that the game takes part in.");

            return null;
        }

        var forced = PropagationContracts.ForcedBy(declared.Replication);

        if (declared.StatedPropagation is { } stated)
        {
            var instead = declared.Propagation switch
            {
                null => "which is no way an event can go. Write Propagation.AllDirections, GameToEcs, EcsToGame or OwnershipBased.",
                { } other when forced is not null && other != forced => $"but one with {declared.StatedReplication} always goes Propagation.{forced}. Remove the Propagation.",
                Propagation.OwnershipBased when declared.Replication == Replication.Anyone => $"where only the owner's game reports it, and {declared.StatedReplication}, where any client raises it. Write Replication.OwnershipBased, without a Propagation.",
                _ => null
            };

            if (instead is not null)
            {
                Report(context, location, "NEVT025", "Propagation the Replication does not allow", $"'{name}' says {stated}, {instead}");

                return null;
            }
        }

        var goes = declared.Goes;

        if (!declared.IsLocal && declared.Scope == EventScope.Server && goes is Propagation.EcsToGame or Propagation.AllDirections)
        {
            var instead = (forced, declared.IsObsolete) switch
            {
                (not null, _) => "State another Scope.",
                (null, true) => "Declare it with [GameEvent] and state Propagation = Propagation.GameToEcs, or state another Scope.",
                (null, false) => "State Propagation = Propagation.GameToEcs, or another Scope."
            };

            Report(context, location, "NEVT028", "No game to do it",
                $"'{name}' goes Propagation.{goes}, so a game is to do it, and EventScope.Server, so no client gets it. {instead}");

            return null;
        }

        return goes;
    }

    /// <summary>Whether the property keeps a value of its own, in a field the compiler adds, rather than computing it.</summary>
    private static bool IsStored(IPropertySymbol property)
        => property.ContainingType.GetMembers().OfType<IFieldSymbol>()
            .Any(field => SymbolEqualityComparer.Default.Equals(field.AssociatedSymbol, property));

    /// <summary>Whether a member that is not a shape can be serialized.</summary>
    private static bool IsSerializable(ITypeSymbol type)
        => type.TypeKind == TypeKind.Enum
           || SerializationHelper.IsVectorLike(type)
           || SerializationHelper.IsINetworkSerializable(type)
           || SerializationHelper.IsINetSerializable(type)
           || SerializationHelper.IsSerializablePrimitive(type.SpecialType);

    /// <summary>How a member names an area or cell. A nullable id is not one: it cannot be serialized.</summary>
    private enum PlaceMemberKind
    {
        Id,
        Shape,
        OptionalShape,
    }

    /// <returns>Null when the type cannot name the place.</returns>
    private static PlaceMemberKind? PlaceMemberKindOf(ITypeSymbol type, string id, string shape)
    {
        var optional = type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T };
        var underlying = optional ? ((INamedTypeSymbol)type).TypeArguments[0] : type;
        var name = underlying.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

        if (name == id && !optional)
            return PlaceMemberKind.Id;

        if (name == shape)
            return optional ? PlaceMemberKind.OptionalShape : PlaceMemberKind.Shape;

        return null;
    }

    /// <summary>The event's data, unless it is written by hand: raw entities and values, in the order the event declares them.</summary>
    private static void EmitData(StringBuilder sb, DeclaredEvent declared)
    {
        if (declared.DataMembers.Count == 0 || declared.ExplicitData is not null)
            return;

        sb.AppendLine($$"""
/// <summary>What {{declared.Symbol.Name}} holds.</summary>
internal struct {{declared.Symbol.Name}}Data
{
""");

        foreach (var member in declared.DataMembers)
            sb.AppendLine($"""
    public {StoredType(member.Type, AsDeclared)} {member.Name};
""");

        sb.AppendLine("""
}

""");
    }

    /// <summary>The members over the data. An event with an entity also keeps the world its entities are read in.</summary>
    private static void EmitMembers(StringBuilder sb, DeclaredEvent declared, bool dataFits)
    {
        if (declared.DataMembers.Count == 0)
            return;

        var data = declared.ExplicitData?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) ?? declared.Symbol.Name + "Data";
        var access = declared.Symbol.IsReadOnly ? "private readonly" : "private";

        sb.AppendLine($"""
    {access} {data} _data;
""");

        if (declared.DataMembers.Any(member => RpcEntityParams.IsShape(member.Type, out _, out _)))
            sb.AppendLine($"""
    {access} {EntityHandle} _world;
""");

        sb.AppendLine();

        foreach (var member in declared.DataMembers)
        {
            var (get, set) = dataFits ? AccessTo(declared, member) : ("throw null!", "throw null!");
            var syntax = (PropertyDeclarationSyntax)member.DeclaringSyntaxReferences[0].GetSyntax();

            sb.AppendLine($$"""
    {{syntax.Modifiers}} {{member.Type.ToDisplayString(AsDeclared)}} {{member.Name}}
    {
""");

            foreach (var accessor in syntax.AccessorList!.Accessors)
                sb.AppendLine($"""
        {$"{accessor.Modifiers} {accessor.Keyword.Text}".TrimStart()} => {(accessor.IsKind(SyntaxKind.GetAccessorDeclaration) ? get : set)};
""");

            sb.AppendLine("""
    }

""");
        }
    }

    /// <summary>The expressions that read a member from the data and write it there.</summary>
    private static (string Get, string Set) AccessTo(DeclaredEvent declared, IPropertySymbol member)
    {
        var field = "_data." + (declared.ExplicitData is { } data ? AccessorModel.Target(data, member)!.Name : member.Name);

        if (RpcEntityParams.IsShape(member.Type, out var shape, out var optional))
        {
            var suffix = optional ? "Optional" : "";
            var named = shape.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

            return ($"_world.Read{suffix}<{named}>({field})", $"{field} = {EntityHandle}.Store{suffix}(ref _world, value)");
        }

        return member.Type.SpecialType == SpecialType.System_Boolean
            ? ($"{field} != 0", $"{field} = value ? (byte)1 : (byte)0")
            : (field, $"{field} = value");
    }

    private static void EmitEvent(SourceProductionContext context, DeclaredEvent declared, string manifest, bool sendable, bool dataFits)
    {
        var ns = declared.Symbol.ContainingNamespace.ToDisplayString();
        var name = declared.Symbol.Name;

        var sb = new StringBuilder();
        sb.AppendLine($$"""
// <auto-generated/>
#nullable enable
using LiteNetLib.Utils;

namespace {{ns}};

""");

        EmitData(sb, declared);

        sb.AppendLine($$"""
partial struct {{name}} : {{(sendable ? NetworkedEventInterface : GameEventInterface)}}
{
""");

        EmitMembers(sb, declared, dataFits);

        if (sendable)
            EmitSending(sb, declared, manifest);

        sb.AppendLine("""
}
""");

        if (sendable)
        {
            sb.AppendLine();
            EmitContract(sb, declared, manifest);
        }

        context.AddSource(ArchetypeNames.HintOf(declared.Symbol, "GameEvent"), sb.ToString());
    }

    /// <summary>What the event's marker interface asks of it.</summary>
    private static void EmitSending(StringBuilder sb, DeclaredEvent declared, string manifest)
    {
        var name = declared.Symbol.Name;

        sb.AppendLine($$"""
    /// <summary>This event's code on the wire, once the host has placed its mod's block.</summary>
    public global::ReadyM.Api.Multiplayer.Protocol.Enums.RelayMessageCode Code
        => {{manifest}}.{{name}}Code + {{manifest}}.Offset;

    /// <summary>Writes this event's members, in the order they are declared.</summary>
    public void WriteNetwork(NetDataWriter writer, in {{SerializationHelper.NetworkContext}} context)
    {
""");

        foreach (var member in declared.Members)
        {
            if (RpcEntityParams.IsShape(member.Type, out _, out var optional))
            {
                var write = optional ? "WriteOptional" : "Write";
                sb.AppendLine($"""
        {RpcEntityParams.EntitySerialization}.{write}(writer, {member.Name}, "{member.Name}");
""");
            }
            else if (SerializationHelper.IsVectorLike(member.Type))
            {
                sb.AppendLine($"""
        {VectorSerialization}.WriteNetwork({member.Name}, writer, in context);
""");
            }
            else if (member.Type is INamedTypeSymbol { TypeKind: TypeKind.Enum, EnumUnderlyingType: { } underlying })
            {
                sb.AppendLine($"""
        writer.Put(({underlying.ToDisplayString()}){member.Name});
""");
            }
            else if (SerializationHelper.IsINetworkSerializable(member.Type))
            {
                sb.AppendLine($"""
        {member.Name}.WriteNetwork(writer, in context);
""");
            }
            else
            {
                sb.AppendLine($"""
        writer.Put({member.Name});
""");
            }
        }

        sb.AppendLine("""
    }
""");
    }

    /// <summary>The event's scope, replication, place members and deserialization, for its coordinator.</summary>
    private static void EmitContract(StringBuilder sb, DeclaredEvent declared, string manifest)
    {
        var name = declared.Symbol.Name;
        var type = declared.Symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        var subject = declared.Subjects.FirstOrDefault();

        var target = declared.Target is { } member
            ? $"networkEvent.{member.Name}.PlayerId"
            : "global::ReadyM.Api.Idents.PlayerId.Invalid";

        sb.AppendLine($$"""
/// <exclude/>
/// <summary>What {{name}} is, for the coordinator that runs its handlers.</summary>
[{{EditorBrowsable}}]
{{DeclarationModel.AccessOf(declared.Symbol)}} sealed class {{name}}Contract : {{ContractInterface}}<{{type}}>
{
    public global::ReadyM.Api.Multiplayer.Protocol.Enums.RelayMessageCode Code
        => {{manifest}}.{{name}}Code + {{manifest}}.Offset;

    public {{AttributesNamespace}}.EventScope Scope => {{AttributesNamespace}}.EventScope.{{declared.Scope}};

    public {{AttributesNamespace}}.Replication Replication => {{AttributesNamespace}}.Replication.{{declared.Replication}};

    public {{EntityHandle}}? Subject(in {{type}} networkEvent)
        => {{SubjectExpression(subject)}};

    public global::ReadyM.Api.Idents.PlayerId Target(in {{type}} networkEvent)
        => {{target}};

""");

        EmitTryPlace(sb, type, "TryArea", "area", FullAreaId, AreaShape, "FullAreaId", declared.AreaMember);
        EmitTryPlace(sb, type, "TryCell", "cell", FullCellId, CellShape, "FullCellId", declared.CellMember);

        EmitTryRead(sb, declared, type);
        EmitReasonSerialization(sb, declared);

        sb.AppendLine("""
}
""");
    }

    /// <summary>The id of the place the event marks <c>[Area]</c> or <c>[Cell]</c>; false when it marks none.</summary>
    private static void EmitTryPlace(
        StringBuilder sb, string type, string method, string output, string id, string shape, string idProperty,
        IPropertySymbol? member)
    {
        sb.AppendLine($$"""
    public bool {{method}}(in {{type}} networkEvent, out {{id}} {{output}})
    {
""");

        switch (member is null ? null : PlaceMemberKindOf(member.Type, id, shape))
        {
            case PlaceMemberKind.Id:
                sb.AppendLine($"""
        {output} = networkEvent.{member!.Name};
        return true;
""");
                break;

            case PlaceMemberKind.Shape:
                sb.AppendLine($"""
        {output} = networkEvent.{member!.Name}.{idProperty};
        return true;
""");
                break;

            case PlaceMemberKind.OptionalShape:
                sb.AppendLine($$"""
        if (networkEvent.{{member!.Name}} is { } named)
        {
            {{output}} = named.{{idProperty}};
            return true;
        }

        {{output}} = default;
        return false;
""");
                break;

            case null:
                sb.AppendLine($"""
        {output} = default;
        return false;
""");
                break;

            default:
                throw new System.ArgumentOutOfRangeException(nameof(member), "Unhandled way of naming a place.");
        }

        sb.AppendLine("""
    }

""");
    }

    private static string SubjectExpression(IPropertySymbol? subject)
    {
        if (subject is null)
            return "null";

        return RpcEntityParams.IsShape(subject.Type, out _, out var optional) && optional
            ? $"networkEvent.{subject.Name} is {{ }} subject ? {EntityHandle}.Of(subject) : null"
            : $"{EntityHandle}.Of(networkEvent.{subject.Name})";
    }

    /// <summary>Reads the members in the order they were written. An entity this end does not have drops the event.</summary>
    private static void EmitTryRead(StringBuilder sb, DeclaredEvent declared, string type)
    {
        sb.AppendLine($$"""
    public bool TryRead({{EntityReader}} entities, NetDataReader reader, in {{SerializationHelper.NetworkContext}} context, out {{type}} networkEvent)
    {
        networkEvent = default;

""");

        for (var i = 0; i < declared.Members.Count; i++)
        {
            var member = declared.Members[i];
            var memberType = member.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

            if (RpcEntityParams.IsShape(member.Type, out var shape, out var optional))
            {
                var read = optional ? "TryReadOptional" : "TryRead";
                var named = shape.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

                sb.AppendLine($"""
        if (!entities.{read}<{named}>(reader, out var {Local(member)}, "{declared.Symbol.Name}", "{member.Name}"))
            return false;
""");
            }
            else if (SerializationHelper.IsVectorLike(member.Type))
            {
                sb.AppendLine($$"""
        var {{Local(member)}} = default({{memberType}});
        if (!{{VectorSerialization}}.TryReadNetwork(ref {{Local(member)}}, reader, in context))
        {
            {{RpcEntityParams.EntitySerialization}}.LogBrokenMember(in context, "{{declared.Symbol.Name}}", "{{member.Name}}");
            return false;
        }

""");
            }
            else if (SerializationHelper.IsINetworkSerializable(member.Type))
            {
                sb.AppendLine($$"""
        var {{Local(member)}} = default({{memberType}});
        if (!{{Local(member)}}.TryReadNetwork(reader, in context))
        {
            {{RpcEntityParams.EntitySerialization}}.LogBrokenMember(in context, "{{declared.Symbol.Name}}", "{{member.Name}}");
            return false;
        }

""");
            }
            else
            {
                sb.AppendLine($"""
        var {Local(member)} = {ReadExpression(member.Type)};
""");
            }
        }

        sb.AppendLine($$"""

        networkEvent = new {{type}}
        {
""");

        for (var i = 0; i < declared.Members.Count; i++)
            sb.AppendLine($"""
            {declared.Members[i].Name} = {Local(declared.Members[i])},
""");

        sb.AppendLine("""
        };

        return true;
    }

""");
    }

    /// <summary>The local a member is read into.</summary>
    private static string Local(IPropertySymbol member) => "read" + member.Name;

    /// <summary>
    /// Serializes a refusal's reason behind a presence byte: an event with a reject type can still be refused
    /// without one, by the policy or by a bare <c>Cancel()</c>.
    /// </summary>
    private static void EmitReasonSerialization(StringBuilder sb, DeclaredEvent declared)
    {
        sb.AppendLine($"""
    public void WriteReason(NetDataWriter writer, in {SerializationHelper.NetworkContext} context, object? reason)
""");

        if (declared.RejectType is { } reject)
        {
            var named = reject.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

            sb.AppendLine($$"""
    {
        if (reason is {{named}} given)
        {
            writer.Put((byte)1);
""");

            if (reject is { TypeKind: TypeKind.Enum, EnumUnderlyingType: { } underlying })
            {
                sb.AppendLine($"""
            writer.Put(({underlying.ToDisplayString()})given);
""");
            }
            else if (SerializationHelper.IsINetworkSerializable(reject))
            {
                sb.AppendLine("""
            given.WriteNetwork(writer, in context);
""");
            }
            else
            {
                sb.AppendLine("""
            writer.Put(given);
""");
            }

            sb.AppendLine($$"""
        }
        else
        {
            writer.Put((byte)0);
        }
    }

    public object? ReadReason(NetDataReader reader, in {{SerializationHelper.NetworkContext}} context)
""");

            if (reject.TypeKind != TypeKind.Enum && SerializationHelper.IsINetworkSerializable(reject))
            {
                sb.AppendLine($$"""
    {
        if (reader.GetByte() != 1)
            return null;

        var reason = default({{named}});
        if (reason.TryReadNetwork(reader, in context))
            return reason;

        {{RpcEntityParams.EntitySerialization}}.LogBrokenReason(in context, "{{declared.Symbol.Name}}");
        return null;
    }
""");
            }
            else
            {
                var read = reject.TypeKind == TypeKind.Enum ? ReadExpression(reject) : $"reader.Get<{named}>()";

                sb.AppendLine($"""
        => reader.GetByte() == 1 ? {read} : (object?)null;
""");
            }
        }
        else
        {
            // Nothing to write and nothing to read: an event that named no reject type is refused bare
            sb.AppendLine($$"""
    {
    }

    public object? ReadReason(NetDataReader reader, in {{SerializationHelper.NetworkContext}} context) => null;
""");
        }

        sb.AppendLine();
    }

    /// <summary>Declares every event this assembly holds. The SDK calls it, with its registry.</summary>
    private static void EmitDeclarations(SourceProductionContext context, List<DeclaredEvent> events)
    {
        var sb = new StringBuilder();
        sb.AppendLine($$"""
// <auto-generated/>

namespace ReadyM.SDK.Generated;

/// <exclude/>
/// <summary>Declares this assembly's game events.</summary>
[{{EditorBrowsable}}]
public static class NetworkedEventDeclarations
{
    public static void DeclareAll({{Registry}} registry)
    {
""");

        foreach (var declared in events)
        {
            var type = declared.Symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            if (declared.IsLocal)
            {
                sb.AppendLine($"""
        registry.DeclareLocal<{type}>();
""");
                continue;
            }

            var contract = $"global::{declared.Symbol.ContainingNamespace.ToDisplayString()}.{declared.Symbol.Name}Contract";

            sb.AppendLine($"""
        registry.Declare<{type}>(new {contract}());
""");
        }

        sb.AppendLine("""
    }
}
""");

        context.AddSource("NetworkedEventDeclarations.g.cs", sb.ToString());
    }

    /// <summary>The expression that reads a plain member, cast where the wire carries an enum's underlying type.</summary>
    private static string ReadExpression(ITypeSymbol type)
    {
        if (type.TypeKind == TypeKind.Enum)
        {
            var underlying = SerializationHelper.GetEnumBaseType(type);
            var named = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

            return $"({named})reader.{SerializationHelper.GetDeserializationMethod(underlying)}()";
        }

        if (SerializationHelper.IsINetSerializable(type))
            return $"reader.Get<{type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}>()";

        return $"reader.{SerializationHelper.GetDeserializationMethod(type.SpecialType)}()";
    }

    /// <summary>The assembly's wire codes, assigned in event name order so every process agrees on them.</summary>
    private static void EmitManifest(
        SourceProductionContext context, string ns, string manifestId, List<DeclaredEvent> events)
    {
        var sb = new StringBuilder();
        sb.AppendLine($$"""
// <auto-generated/>
using ReadyM.Api.Multiplayer.Protocol.Enums;

namespace {{ns}};

/// <exclude/>
/// <summary>Where this mod's network events get their wire codes.</summary>
[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
public static class {{ManifestClassName}}
{
    /// <summary>This set's stable identity: the assembly that declares it.</summary>
    public const string Id = "{{manifestId}}";

    /// <summary>How many codes this set takes.</summary>
    public const ushort TotalEventCount = {{events.Count}};

    /// <summary>Set once at mod startup, before any event is raised or received.</summary>
    public static ushort Offset { get; set; }

""");

        for (var i = 0; i < events.Count; i++)
        {
            sb.AppendLine($"""
    public const RelayMessageCode {events[i].Symbol.Name}Code =
        (RelayMessageCode)(RelayMessageCode.MinAnyCustomEvent + {i});

""");
        }

        sb.AppendLine("""
}
""");

        context.AddSource($"{ManifestClassName}.g.cs", sb.ToString());
    }

    private static void Report(
        SourceProductionContext context, Location? location, string id, string title, string message)
        => context.ReportDiagnostic(Error(location, id, title, message));

    internal static Diagnostic Error(Location? location, string id, string title, string message)
        => Diagnostic.Create(
            new DiagnosticDescriptor(id, title, message, "NetworkedEvent", DiagnosticSeverity.Error, true),
            location);

    /// <summary>One declared event struct, with what its attribute and members say.</summary>
    private sealed class DeclaredEvent
    {
        public DeclaredEvent(INamedTypeSymbol symbol, AttributeData declaration, Compilation compilation)
        {
            Symbol = symbol;
            HasArguments = declaration.ConstructorArguments.Length > 0;

            // [NetworkedEvent] takes the scope and then the policy
            IsObsolete = declaration.AttributeClass?.ToDisplayString() == NetworkedEventAttribute;
            var scope = IsObsolete
                ? declaration.ConstructorArguments.Take(1)
                : declaration.NamedArguments.Where(n => n.Key == "Scope").Select(n => n.Value);
            var replication = IsObsolete ? declaration.ConstructorArguments.Skip(1) : declaration.ConstructorArguments;

            foreach (var argument in scope)
                Scope = AttributeUtils.EnumArgument(argument, EventScope.Server);

            foreach (var argument in replication)
            {
                var name = AttributeUtils.EnumMemberName(argument);

                Replication = ReplicationOf(name);
                StatedReplication = name is null ? $"({argument.Type?.Name}){argument.Value}" : $"{argument.Type?.Name}.{name}";
            }

            RejectType = declaration.NamedArguments
                .FirstOrDefault(n => n.Key == "Reject").Value.Value as INamedTypeSymbol;

            foreach (var argument in declaration.NamedArguments.Where(n => n.Key == "Propagation").Select(n => n.Value))
            {
                var name = AttributeUtils.EnumMemberName(argument);

                Propagation = System.Enum.TryParse<Propagation>(name, out var propagation) ? propagation : null;
                StatedPropagation = name is null ? $"(Propagation){argument.Value}" : $"Propagation.{name}";
            }

            ExplicitData = AttributeOf(symbol, ExplicitDataAttribute)?.ConstructorArguments.FirstOrDefault().Value as INamedTypeSymbol;
            IsNative = ExplicitData is not null && AttributeOf(ExplicitData, NativeEventAttribute) is not null;

            Members = [.. symbol.GetMembers().OfType<IPropertySymbol>()
                .Where(p => !p.IsStatic && p.SetMethod is not null && (p.IsPartialDefinition || IsObsolete))];
            DataMembers = [.. Members.Where(m => m.IsPartialDefinition && !(IsObsolete && m.PartialImplementationPart is not null))];
            MembersWithoutField = ExplicitData is { } data ? [.. DataMembers.Where(m => !HasField(data, m, compilation))] : [];
            Subjects = [.. Members.Where(m => IsMarked(m, "Subject"))];
            Target = Members.FirstOrDefault(m => IsMarked(m, "Target"));
            AreaMember = Members.FirstOrDefault(m => IsMarked(m, "Area"));
            CellMember = Members.FirstOrDefault(m => IsMarked(m, "Cell"));
        }

        /// <summary>The attributes that say what a member is to the event.</summary>
        public static readonly string[] Marks = ["Subject", "Target", "Area", "Cell"];

        public INamedTypeSymbol Symbol { get; }

        /// <summary>Whether its attribute was given its required arguments.</summary>
        public bool HasArguments { get; }

        /// <summary>Whether <c>[NetworkedEvent]</c> declares it, whose members may be plain properties.</summary>
        public bool IsObsolete { get; }

        /// <summary>Null when the declaration states none.</summary>
        public EventScope? Scope { get; }

        /// <summary>Who may raise it, or None for a local event. Null when the declaration's value has no name.</summary>
        public Replication? Replication { get; }

        /// <summary>The value the declaration has, for the errors about it. Null only without the attribute's arguments.</summary>
        public string? StatedReplication { get; }

        /// <summary>Whether it stays on the machine that raised it.</summary>
        public bool IsLocal => Replication == Archetypes.Replication.None;

        /// <summary>What the declaration has that only an event that is sent can use, as an error names it.</summary>
        public List<string> StatedForSending =>
        [
            .. Scope is null ? [] : new[] { "a Scope" },
            .. RejectType is null ? [] : new[] { "a Reject" },
            .. Target is null ? [] : new[] { "a [Target]" }
        ];

        /// <summary>Whether C++ reads its data, as <c>[NativeEvent]</c> on it says.</summary>
        public bool IsNative { get; }

        /// <summary>Which way it goes between the game and the ECS. Null when the declaration states none, or a value without a name.</summary>
        public Propagation? Propagation { get; }

        /// <summary>Which way it goes: what its Replication forces, else what it states, else both ways.</summary>
        public Propagation Goes => PropagationContracts.ForcedBy(Replication) ?? Propagation ?? Archetypes.Propagation.AllDirections;

        /// <summary>The Propagation the declaration has, for the errors about it. Null when it states none.</summary>
        public string? StatedPropagation { get; }

        /// <summary>The declared <c>Reject</c> type, or null.</summary>
        public INamedTypeSymbol? RejectType { get; }

        /// <summary>The struct <c>[ExplicitGameEventData]</c> names, or null when the data is generated.</summary>
        public INamedTypeSymbol? ExplicitData { get; }

        /// <summary>
        /// What is sent, in the order it is declared: the partial properties, and under <c>[NetworkedEvent]</c> the plain ones too.
        /// </summary>
        public List<IPropertySymbol> Members { get; }

        /// <summary>
        /// The members kept in the data. Under <c>[NetworkedEvent]</c> a plain property, or a partial one implemented by hand, keeps its
        /// own value.
        /// </summary>
        public List<IPropertySymbol> DataMembers { get; }

        /// <summary>The members of the data that <see cref="ExplicitData"/> has no field for.</summary>
        public List<IPropertySymbol> MembersWithoutField { get; }

        public List<IPropertySymbol> Subjects { get; }

        public IPropertySymbol? Target { get; }

        /// <summary>The member marked <c>[Area]</c>.</summary>
        public IPropertySymbol? AreaMember { get; }

        /// <summary>The member marked <c>[Cell]</c>.</summary>
        public IPropertySymbol? CellMember { get; }

        /// <summary>
        /// By name, as <see cref="AttributeUtils.EnumArgument{TMirror}"/> reads an enum, so a value without one is told apart.
        /// The names of the obsolete Policy are read as what they became.
        /// </summary>
        private static Replication? ReplicationOf(string? name) => name switch
        {
            "None" => Archetypes.Replication.None,
            "Anyone" => Archetypes.Replication.Anyone,
            "ServerAuthoritative" => Archetypes.Replication.ServerAuthoritative,
            "OwnershipBased" or "SubjectOwner" => Archetypes.Replication.OwnershipBased,
            "MasterClientBased" or "AreaMaster" or "CellMaster" => Archetypes.Replication.MasterClientBased,
            _ => null
        };

        public static bool IsMarked(ISymbol member, string mark)
            => member.GetAttributes().Any(a => a.AttributeClass?.Name == mark + "Attribute");
    }

    /// <summary>Mirrors <c>ReadyM.SDK.Attributes.EventScope</c>, which a generator cannot reference.</summary>
    private enum EventScope
    {
        Server,
        Global,
        Single,
        Area,
        Cell,
    }
}
