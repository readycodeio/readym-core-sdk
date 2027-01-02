using System.Reflection;
using Microsoft.CodeAnalysis;
using ReadyM.Api.Generators.Archetypes;
using Xunit;

namespace ReadyM.Api.Generators.Tests.Events;

/// <summary>
/// A network event is declared in a mod's Common project and handled on either side by staged handlers. The
/// declaration decides who receives it and who may raise it; the handlers decide what happens, in an order the
/// stage names rather than a priority number. These describe what the generators owe that design, and all of
/// them fail until the generators exist.
/// </summary>
public class NetworkedEventTests(ITestOutputHelper output)
{
    private static readonly Assembly[] Common =
    [
        typeof(Api.Multiplayer.ComponentWriteContext).Assembly,
        typeof(SDK.Attributes.GameEventAttribute).Assembly
    ];

    private static readonly Assembly[] Server = [.. Common, typeof(SDK.Server.Entities.IEntities).Assembly];

    private static readonly Assembly[] Client = [.. Common, typeof(SDK.Client.Entities.IEntities).Assembly];

    /// <summary>A client mod cannot see the server SDK, which is how the generator tells the sides apart.</summary>
    private static readonly string[] AsAClientMod =
    [
        typeof(Relay.Server.Sdk.Rpc.ServerRpcHandlersBase).Assembly.GetName().Name!,
    ];

    private const string Marker = "global::ReadyM.SDK.Events.INetworkedEvent";

    private const string EntitySerialization = "global::ReadyM.SDK.Entities.RpcEntitySerializationHelper";

    private const string Shapes = """
        using ReadyM.SDK.Attributes;

        namespace Other.Common;

        [Archetype]
        public readonly partial struct Hero { }

        [Archetype(Networked = false)]
        public readonly partial struct Prop { }
        """;

    private const string Events = """
        using ReadyM.SDK.Attributes;
        using ReadyM.SDK.Archetypes.Core;

        namespace Other.Common;

        public enum HitReject { OutOfRange, Invulnerable }

        [GameEvent(Replication.OwnershipBased, Scope = EventScope.Cell, Reject = typeof(HitReject))]
        public partial struct HitEvent
        {
            [Subject] public partial Hero Attacker { get; set; }
            public partial Hero? Victim { get; set; }
            public partial int Damage { get; set; }
        }

        [GameEvent(Replication.ServerAuthoritative, Scope = EventScope.Server)]
        public partial struct AuditEvent
        {
            [Subject] public partial Hero Who { get; set; }
        }

        [GameEvent(Replication.ServerAuthoritative, Scope = EventScope.Single)]
        public partial struct WhisperEvent
        {
            [Subject] public partial Hero From { get; set; }
            [Target] public partial Player To { get; set; }
            public partial int Line { get; set; }
        }
        """;

    private const string ServerHandlers = """
        using ReadyM.SDK.Attributes;
        using ReadyM.SDK.Events;
        using Other.Common;

        namespace Other.Server;

        [Service]
        public partial class Referee
        {
            [EventHandler(Stage.Validate)]
            public void Check(in HitEvent e, EventContext ctx) { }

            [EventHandler(Stage.Filter)]
            public void Soften(ref HitEvent e, EventContext ctx) { }

            [EventHandler(Stage.Apply)]
            public void Land(in HitEvent e) { }

            [EventHandler(Stage.Observe)]
            public void Count(in HitEvent e, EventContext ctx) { }

            [EventHandler(Stage.Rejected)]
            public void Refused(in HitEvent e, HitReject reason, EventContext ctx) { }
        }
        """;

    private const string ClientHandlers = """
        using ReadyM.SDK.Attributes;
        using ReadyM.SDK.Events;
        using Other.Common;

        namespace Other.Client;

        [Service]
        public partial class HitView
        {
            [EventHandler(Stage.Apply)]
            public void Play(in HitEvent e) { }

            [EventHandler(Stage.Observe, After = "Other.Scoreboard")]
            public void Log(in HitEvent e, EventContext ctx) { }

            [EventHandler(Stage.Rejected)]
            public void Fizzle(in HitEvent e, HitReject reason, EventContext ctx) { }
        }
        """;

    // -- the declaration ------------------------------------------------------------------------------

    [Fact]
    public void An_event_declaration_compiles() => AssertCompiles(RunCommon());

    [Fact]
    public void Every_event_struct_gains_the_marker()
    {
        var common = Generated(RunCommon());

        Assert.Contains($"partial struct HitEvent : {Marker}", common);
        Assert.Contains($"partial struct AuditEvent : {Marker}", common);
        Assert.Contains($"partial struct WhisperEvent : {Marker}", common);
    }

    /// <summary>Both ends assign the same id to the same event, or they misread each other's stream.</summary>
    [Fact]
    public void Every_event_gets_an_id_from_a_manifest_named_for_its_assembly()
    {
        var common = Generated(RunCommon());

        Assert.Contains("class NetworkedEventManifest", common);
        Assert.Contains("public const string Id = \"Other.Common\";", common);
        Assert.Contains("AuditEventCode", common);
        Assert.Contains("HitEventCode", common);
        Assert.Contains("WhisperEventCode", common);
    }

    /// <summary>Ordinal by name, so the codes do not depend on the order the declarations are read in.</summary>
    [Fact]
    public void The_ids_are_assigned_in_name_order()
    {
        var common = Generated(RunCommon());

        Assert.True(
            common.IndexOf("AuditEventCode", StringComparison.Ordinal)
            < common.IndexOf("HitEventCode", StringComparison.Ordinal));
        Assert.True(
            common.IndexOf("HitEventCode", StringComparison.Ordinal)
            < common.IndexOf("WhisperEventCode", StringComparison.Ordinal));
    }

    [Fact]
    public void A_shape_member_travels_as_its_entity_and_a_nullable_one_may_be_absent()
    {
        var common = Generated(RunCommon());

        Assert.Contains($"{EntitySerialization}.Write(writer, Attacker, \"Attacker\");", common);
        Assert.Contains($"{EntitySerialization}.WriteOptional(writer, Victim, \"Victim\");", common);
    }

    [Fact]
    public void Plain_members_serialize_in_declaration_order()
    {
        var common = Generated(RunCommon());

        Assert.True(
            common.IndexOf("\"Victim\"", StringComparison.Ordinal)
            < common.IndexOf("writer.Put(Damage);", StringComparison.Ordinal));
    }

    /// <summary>The two attributes say the same, so they generate the same, whichever of them a mod uses.</summary>
    [Theory]
    [InlineData("Policy.Anyone", "Replication.Anyone")]
    [InlineData("Policy.ServerAuthoritative", "Replication.ServerAuthoritative")]
    [InlineData("Policy.SubjectOwner", "Replication.OwnershipBased")]
    [InlineData("Policy.AreaMaster", "Replication.MasterClientBased", "[Area] public partial FullAreaId Where { get; set; }")]
    [InlineData("Policy.CellMaster", "Replication.MasterClientBased", "[Cell] public partial FullCellId Where { get; set; }")]
    public void A_networked_event_generates_as_the_equal_game_event(string policy, string replication, string place = "")
    {
        var obsolete = Generated(RunCommon(Placed($"[NetworkedEvent(EventScope.Cell, {policy}, Reject = typeof(HitReject))]", place)));
        var current = Generated(RunCommon(Placed($"[GameEvent({replication}, Scope = EventScope.Cell, Reject = typeof(HitReject))]", place)));

        Assert.Contains($"public {Attributes}.Replication Replication => {Attributes}.{replication};", current);
        Assert.Contains($"public {Attributes}.EventScope Scope => {Attributes}.EventScope.Cell;", current);
        Assert.Equal(current, obsolete);
    }

    [Fact]
    public void Both_is_read_as_anyone()
        => Assert.Contains(
            $"public {Attributes}.Replication Replication => {Attributes}.Replication.Anyone;",
            Generated(RunCommon(Placed("[GameEvent(Replication.Both, Scope = EventScope.Cell)]"))));

    [Theory]
    [InlineData("[GameEvent(Replication.OwnershipBased, Scope = EventScope.Cell, Reject = typeof(HitReject))]")]
    [InlineData("[NetworkedEvent(EventScope.Cell, Policy.SubjectOwner, Reject = typeof(HitReject))]")]
    public void An_event_is_handled_whichever_attribute_declares_it(string declaration)
    {
        const string handler = """
            using ReadyM.SDK.Attributes;
            using Other.Common;
            namespace Other.Server;
            [Service]
            public partial class Watch
            {
                [EventHandler(Stage.Rejected)]
                public void Refused(in PlacedEvent e, HitReject reason) { }
            }
            """;

        var result = RunServerWith(handler, Placed(declaration));

        AssertCompiles(result);
        Assert.Contains("registry.AddHandlers<", Generated(result));
    }

    // -- what a declaration may not say ---------------------------------------------------------------

    [Fact]
    public void An_event_without_a_scope_is_an_error()
    {
        var error = Assert.Single(EventErrors(Placed("[GameEvent(Replication.Anyone)]")));

        Assert.Equal("NEVT022", error.Id);
        Assert.Contains("'PlacedEvent' says Replication.Anyone and states no Scope.", error.GetMessage());
    }

    /// <summary>The first value of the scope enum is a value as any other, not the same as saying none.</summary>
    [Fact]
    public void A_stated_server_scope_is_not_a_missing_one()
        => Assert.Empty(EventErrors(Placed("[GameEvent(Replication.Anyone, Scope = EventScope.Server)]")));

    [Theory]
    [InlineData("[GameEvent((Replication)42, Scope = EventScope.Cell)]", "(Replication)42")]
    [InlineData("[NetworkedEvent(EventScope.Cell, (Policy)42)]", "(Policy)42")]
    public void A_value_that_names_nobody_who_may_raise_is_an_error(string declaration, string value)
    {
        var error = Assert.Single(EventErrors(Placed(declaration)));

        Assert.Equal("NEVT016", error.Id);
        Assert.Contains($"'PlacedEvent' says {value}", error.GetMessage());
    }

    /// <summary>The compiler says so, and nothing of ours repeats it.</summary>
    [Theory]
    [InlineData("[GameEvent]")]
    [InlineData("[GameEvent(Scope = EventScope.Cell)]")]
    [InlineData("[NetworkedEvent(EventScope.Cell)]")]
    public void An_event_without_a_replication_does_not_compile(string declaration)
    {
        var result = RunCommon(Placed(declaration));

        Assert.Empty(result.CompilationDiagnostics);
        Assert.Equal("CS7036", Assert.Single(result.OutputDiagnostics, d => d.Severity == DiagnosticSeverity.Error).Id);
    }

    [Fact]
    public void Both_attributes_on_one_event_is_an_error()
    {
        var error = Assert.Single(EventErrors(Placed("""
            [GameEvent(Replication.Anyone, Scope = EventScope.Cell)]
            [NetworkedEvent(EventScope.Cell, Policy.Anyone)]
            """)));

        Assert.Equal("NEVT024", error.Id);
    }

    [Fact]
    public void A_single_scoped_event_without_a_target_is_an_error()
        => AssertError("NEVT001", """
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            [GameEvent(Replication.ServerAuthoritative, Scope = EventScope.Single)]
            public partial struct LonelyEvent { [Subject] public partial Hero Who { get; set; } }
            """);

    [Fact]
    public void A_target_on_an_event_that_is_not_single_scoped_is_an_error()
        => AssertError("NEVT002", """
            using ReadyM.SDK.Attributes;
            using ReadyM.SDK.Archetypes.Core;
            namespace Other.Common;
            [GameEvent(Replication.OwnershipBased, Scope = EventScope.Cell)]
            public partial struct MisaimedEvent
            {
                [Subject] public partial Hero Who { get; set; }
                [Target] public partial Player To { get; set; }
            }
            """);

    [Fact]
    public void An_area_scoped_event_with_no_subject_and_no_area_member_is_an_error()
        => AssertError("NEVT003", """
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            [GameEvent(Replication.ServerAuthoritative, Scope = EventScope.Area)]
            public partial struct NowhereEvent { public partial int What { get; set; } }
            """);

    [Fact]
    public void A_policy_that_checks_the_subject_needs_one()
        => AssertError("NEVT004", """
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            [GameEvent(Replication.OwnershipBased, Scope = EventScope.Global)]
            public partial struct SubjectlessEvent { public partial int What { get; set; } }
            """);

    /// <summary>The counterpart to NEVT004: a policy that checks nothing needs nothing to check.</summary>
    [Fact]
    public void A_policy_that_checks_nobody_needs_no_subject()
        => AssertNoError("""
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            [GameEvent(Replication.Anyone, Scope = EventScope.Global)]
            public partial struct ShoutEvent { public partial int What { get; set; } }
            """);

    /// <summary>
    /// A master policy reads the area the event names, not a subject. The sender is the origin the server already
    /// knows, so naming it again in the event would only be a way to name someone else.
    /// </summary>
    [Fact]
    public void An_area_master_event_that_names_its_area_needs_no_subject()
        => AssertNoError("""
            using ReadyM.Api.Idents;
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            [GameEvent(Replication.MasterClientBased, Scope = EventScope.Server)]
            public partial struct WeatherEvent
            {
                [Area] public partial FullAreaId Where { get; set; }
                public partial int Kind { get; set; }
            }
            """);

    [Fact]
    public void A_cell_master_event_that_names_its_cell_needs_no_subject()
        => AssertNoError("""
            using ReadyM.Api.Idents;
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            [GameEvent(Replication.MasterClientBased, Scope = EventScope.Server)]
            public partial struct RespawnEvent
            {
                [Cell] public partial FullCellId Where { get; set; }
            }
            """);

    /// <summary>A subject does not stand in for the area: whose area it is in is not what the policy asks.</summary>
    [Fact]
    public void An_area_master_event_has_to_name_its_area()
        => AssertError("NEVT007", """
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            [GameEvent(Replication.MasterClientBased, Scope = EventScope.Server)]
            public partial struct UnplacedEvent { [Subject] public partial Hero Who { get; set; } }
            """);

    [Theory]
    [InlineData("[GameEvent(Replication.MasterClientBased, Scope = EventScope.Server)]")]
    [InlineData("[NetworkedEvent(EventScope.Server, Policy.CellMaster)]")]
    [InlineData("[NetworkedEvent(EventScope.Server, Policy.AreaMaster)]")]
    public void A_master_client_event_has_to_name_its_area_or_its_cell(string declaration)
        => AssertError("NEVT007", $$"""
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            {{declaration}}
            public partial struct UnplacedEvent { [Subject] public partial Hero Who { get; set; } }
            """);

    [Theory]
    [InlineData("[Area] public partial FullAreaId Region { get; set; }")]
    [InlineData("[Cell] public partial FullCellId Room { get; set; }")]
    public void A_master_client_event_may_name_either_place(string places)
        => AssertNoError($$"""
            using ReadyM.Api.Idents;
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            [GameEvent(Replication.MasterClientBased, Scope = EventScope.Server)]
            public partial struct BellEvent { {{places}} }
            """);

    /// <summary>One master is asked, and nothing says which of the two it is.</summary>
    [Theory]
    [InlineData("[GameEvent(Replication.MasterClientBased, Scope = EventScope.Cell)]")]
    [InlineData("[NetworkedEvent(EventScope.Cell, Policy.AreaMaster)]")]
    [InlineData("[NetworkedEvent(EventScope.Cell, Policy.CellMaster)]")]
    public void A_master_client_event_may_not_name_both_places(string declaration)
    {
        var error = Assert.Single(EventErrors(Placed(
            declaration, "[Area] public partial FullAreaId Region { get; set; } [Cell] public partial FullCellId Room { get; set; }")));

        Assert.Equal("NEVT007", error.Id);
        Assert.Contains("names both an [Area] and a [Cell]", error.GetMessage());
    }

    /// <summary>Each obsolete policy names the place it checks, so the other one does not stand in for it.</summary>
    [Theory]
    [InlineData("Policy.AreaMaster", "[Cell] public partial FullCellId Where { get; set; }")]
    [InlineData("Policy.CellMaster", "[Area] public partial FullAreaId Where { get; set; }")]
    public void An_obsolete_master_policy_has_to_name_its_own_place(string policy, string place)
        => Assert.Equal("NEVT007", Assert.Single(EventErrors(Placed($"[NetworkedEvent(EventScope.Cell, {policy})]", place))).Id);

    [Fact]
    public void An_area_member_has_to_be_an_area()
        => AssertError("NEVT009", """
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            [GameEvent(Replication.ServerAuthoritative, Scope = EventScope.Area)]
            public partial struct MisnamedEvent { [Area] public partial int Where { get; set; } }
            """);

    /// <summary>
    /// A nullable id has no way onto the wire, so it cannot name a place. A nullable shape can, since a shape
    /// travels as its entity's id and may be absent.
    /// </summary>
    [Fact]
    public void A_nullable_place_id_cannot_name_a_place()
        => AssertError("NEVT009", """
            using ReadyM.Api.Idents;
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            [GameEvent(Replication.MasterClientBased, Scope = EventScope.Server)]
            public partial struct MaybeEvent { [Cell] public partial FullCellId? Where { get; set; } }
            """);

    /// <summary>
    /// A member the event has no way to send is a mistake in the declaration, and says so. It used to throw inside
    /// the generator, which the compiler reports only as a warning, and every event in the assembly then lost its
    /// generated code without an error anywhere.
    /// </summary>
    [Fact]
    public void A_member_that_cannot_travel_is_an_error_not_a_crash()
        => AssertError("NEVT014", """
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            [GameEvent(Replication.Anyone, Scope = EventScope.Global)]
            public partial struct VagueEvent { public partial int? Volume { get; set; } }
            """);

    /// <summary>
    /// A member travels as a property. A field would go unsent and arrive as its default, so it is refused rather
    /// than left out of the payload.
    /// </summary>
    [Fact]
    public void A_field_is_an_error_not_a_member_left_unsent()
        => AssertError("NEVT015", """
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            [GameEvent(Replication.Anyone, Scope = EventScope.Global)]
            public partial struct FieldedEvent { public int Volume; }
            """);

    /// <summary>
    /// A vector travels the way a component's vector field does, through the same extensions, so an event and a
    /// component holding one put the same bytes on the wire.
    /// </summary>
    [Fact]
    public void A_vector_member_travels_as_a_components_does()
    {
        var generated = Generated(RunCommon("""
            using System.Numerics;
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            [GameEvent(Replication.Anyone, Scope = EventScope.Global)]
            public partial struct LandingEvent
            {
                public partial Vector2 Flat { get; set; }
                public partial Vector3 Where { get; set; }
                public partial Vector4 Tint { get; set; }
            }
            """));

        Assert.Contains("global::ReadyM.Api.Multiplayer.Extensions.VectorSerializationExtensions.WriteNetwork(Where, writer, in context);", generated);
        Assert.Contains("global::ReadyM.Api.Multiplayer.Extensions.VectorSerializationExtensions.TryReadNetwork(ref readWhere, reader, in context))", generated);
        Assert.DoesNotContain("writer.Put(Where)", generated);
    }

    [Fact]
    public void A_value_member_and_a_value_reason_are_given_the_context_and_an_id_is_not()
    {
        var generated = Generated(RunCommon("""
            using LiteNetLib.Utils;
            using ReadyM.Api.Idents;
            using ReadyM.Api.Multiplayer.Serialization;
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            public struct Weight : INetworkSerializable
            {
                public int Grams;
                public void WriteNetwork(NetDataWriter writer, in NetworkSerializationContext context) => writer.Put(Grams);
                public bool TryReadNetwork(NetDataReader reader, in NetworkSerializationContext context) => reader.TryGetInt(out Grams);
            }
            [GameEvent(Replication.Anyone, Scope = EventScope.Global, Reject = typeof(Weight))]
            public partial struct WeighedEvent
            {
                public partial Weight Load { get; set; }
                public partial PlayerId By { get; set; }
            }
            """));

        Assert.Contains("Load.WriteNetwork(writer, in context);", generated);
        Assert.Contains("if (!readLoad.TryReadNetwork(reader, in context))", generated);
        Assert.Contains("given.WriteNetwork(writer, in context);", generated);
        Assert.Contains("if (reason.TryReadNetwork(reader, in context))", generated);
        Assert.Contains("writer.Put(By);", generated);
        Assert.Contains("var readBy = reader.Get<global::ReadyM.Api.Idents.PlayerId>();", generated);
    }

    [Fact]
    public void A_vector_member_is_not_an_error()
        => AssertNoError("""
            using System.Numerics;
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            [GameEvent(Replication.Anyone, Scope = EventScope.Global)]
            public partial struct LandingEvent { public partial Vector3 Where { get; set; } }
            """);

    /// <summary>An enum travels as its underlying type, so a byte enum is one byte on the wire.</summary>
    [Fact]
    public void An_enum_member_travels_as_its_underlying_type()
    {
        var generated = Generated(RunCommon("""
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            public enum Posture : byte { Standing, Sitting }
            [GameEvent(Replication.Anyone, Scope = EventScope.Global)]
            public partial struct SatEvent { public partial Posture Posture { get; set; } }
            """));

        Assert.Contains("writer.Put((byte)Posture);", generated);
        Assert.Contains("(global::Other.Common.Posture)reader.GetByte()", generated);
    }

    /// <summary>One event that cannot be sent does not take the rest of the assembly's events down with it.</summary>
    [Fact]
    public void An_event_that_cannot_travel_leaves_the_others_generated()
    {
        var generated = Generated(RunCommon("""
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            [GameEvent(Replication.Anyone, Scope = EventScope.Global)]
            public partial struct VagueEvent { public partial int? Volume { get; set; } }
            [GameEvent(Replication.Anyone, Scope = EventScope.Global)]
            public partial struct ClearEvent { public partial int Volume { get; set; } }
            """));

        Assert.Contains("public sealed class ClearEventContract", generated);
        Assert.DoesNotContain("public sealed class VagueEventContract", generated);
    }

    [Fact]
    public void A_cell_member_has_to_be_a_cell()
        => AssertError("NEVT009", """
            using ReadyM.Api.Idents;
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            [GameEvent(Replication.ServerAuthoritative, Scope = EventScope.Cell)]
            public partial struct MisnamedEvent { [Cell] public partial AreaId Where { get; set; } }
            """);

    /// <summary>A cell-scoped event takes its audience from a cell, so naming an area does not give it one.</summary>
    [Fact]
    public void A_cell_scoped_event_naming_only_an_area_has_no_audience()
        => AssertError("NEVT003", """
            using ReadyM.Api.Idents;
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            [GameEvent(Replication.ServerAuthoritative, Scope = EventScope.Cell)]
            public partial struct AstrayEvent { [Area] public partial FullAreaId Where { get; set; } }
            """);

    /// <summary>
    /// What the coordinator reads the named area and cell through, for the audience and for the master
    /// policies. An area named as an id is read as it is, and one named as the shape through its id.
    /// </summary>
    [Fact]
    public void The_contract_reads_the_area_and_cell_the_event_names()
    {
        var generated = Generated(RunCommon("""
            using ReadyM.Api.Idents;
            using ReadyM.SDK.Attributes;
            using ReadyM.SDK.Archetypes.Core;
            namespace Other.Common;
            [GameEvent(Replication.MasterClientBased, Scope = EventScope.Area)]
            public partial struct ByIdEvent { [Area] public partial FullAreaId Where { get; set; } }
            [GameEvent(Replication.MasterClientBased, Scope = EventScope.Area)]
            public partial struct ByShapeEvent { [Area] public partial Area Where { get; set; } }
            [GameEvent(Replication.MasterClientBased, Scope = EventScope.Cell)]
            public partial struct ByCellEvent { [Cell] public partial FullCellId Where { get; set; } }
            """));

        Assert.Contains("area = networkEvent.Where;", generated);
        Assert.Contains("area = networkEvent.Where.FullAreaId;", generated);
        Assert.Contains("cell = networkEvent.Where;", generated);
    }

    [Fact]
    public void Two_subjects_are_an_error()
        => AssertError("NEVT005", """
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            [GameEvent(Replication.OwnershipBased, Scope = EventScope.Cell)]
            public partial struct TwofoldEvent
            {
                [Subject] public partial Hero One { get; set; }
                [Subject] public partial Hero Two { get; set; }
            }
            """);

    [Fact]
    public void A_member_whose_shape_is_never_networked_is_an_error()
        => AssertError("NEVT006", """
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            [GameEvent(Replication.OwnershipBased, Scope = EventScope.Cell)]
            public partial struct UnsendableEvent
            {
                [Subject] public partial Hero Who { get; set; }
                public partial Prop Thing { get; set; }
            }
            """);

    // -- the data and the shape over it ---------------------------------------------------------------

    private const string Handover = """
        using ReadyM.SDK.Attributes;
        namespace Other.Common;
        [GameEvent(Replication.OwnershipBased, Scope = EventScope.Server)]
        public partial struct HandoverEvent
        {
            [Subject] public partial Hero From { get; set; }
            public partial Hero? To { get; set; }
            public partial bool Signed { get; set; }
            public partial int Count { get; set; }
        }
        """;

    [Fact]
    public void The_data_holds_raw_entities_and_values_in_the_order_they_are_declared()
    {
        var result = RunCommon(Handover);
        AssertCompiles(result);

        var data = result.OutputCompilation.GetTypeByMetadataName("Other.Common.HandoverEventData")!;
        Assert.Equal(Accessibility.Internal, data.DeclaredAccessibility);
        Assert.Equal(
            [("From", "RawEntity"), ("To", "RawEntity"), ("Signed", "Byte"), ("Count", "Int32")],
            data.GetMembers().OfType<IFieldSymbol>().Select(field => (field.Name, field.Type.Name)));
    }

    [Fact]
    public void The_members_read_and_write_the_data()
    {
        var generated = Generated(RunCommon(Handover));

        Assert.Contains("public partial global::Other.Common.Hero From", generated);
        Assert.Contains("get => _world.Read<global::Other.Common.Hero>(_data.From);", generated);
        Assert.Contains($"set => _data.From = {Handle}.Store(ref _world, value);", generated);
        Assert.Contains("get => _world.ReadOptional<global::Other.Common.Hero>(_data.To);", generated);
        Assert.Contains($"set => _data.To = {Handle}.StoreOptional(ref _world, value);", generated);
        Assert.Contains("get => _data.Signed != 0;", generated);
        Assert.Contains("set => _data.Signed = value ? (byte)1 : (byte)0;", generated);
        Assert.Contains("get => _data.Count;", generated);
        Assert.Contains("set => _data.Count = value;", generated);
    }

    /// <summary>Only an entity needs the world, and an event without members needs nothing.</summary>
    [Fact]
    public void An_event_keeps_only_what_its_members_need()
    {
        var result = RunCommon("""
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            [GameEvent(Replication.Anyone, Scope = EventScope.Global)]
            public partial struct RungEvent { public partial int Times { get; set; } }
            [GameEvent(Replication.Anyone, Scope = EventScope.Global)]
            public partial struct SilenceEvent;
            """);

        AssertCompiles(result);
        Assert.Equal(["_data"], FieldsOf(result, "RungEvent"));
        Assert.Empty(FieldsOf(result, "SilenceEvent"));
    }

    [Fact]
    public void A_member_keeps_its_modifiers_and_its_nullability()
    {
        var result = RunCommon("""
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            [GameEvent(Replication.Anyone, Scope = EventScope.Global)]
            public partial struct NotedEvent
            {
                public required partial int Page { get; init; }
                internal partial int Line { get; set; }
                public partial int Column { get; internal set; }
                public partial string? Text { get; set; }
            }
            [GameEvent(Replication.OwnershipBased, Scope = EventScope.Server)]
            public readonly partial struct FixedEvent
            {
                [Subject] public partial Hero Who { get; init; }
                public partial bool Done { get; init; }
            }
            """);

        AssertCompiles(result);
        Assert.DoesNotContain(result.OutputDiagnostics, d => d.Severity == DiagnosticSeverity.Warning && d.Location.SourceTree?.FilePath.Contains("NotedEvent") == true);
        Assert.DoesNotContain(result.OutputDiagnostics, d => d.Id is "CS9256" or "CS8826" or "CS8619");
    }

    /// <summary>A computed member stores nothing, so it is neither sent nor asked to be partial.</summary>
    [Fact]
    public void A_computed_member_is_left_to_the_event()
    {
        var result = RunCommon("""
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            [GameEvent(Replication.Anyone, Scope = EventScope.Global)]
            public partial struct MeasuredEvent
            {
                public partial int Metres { get; set; }
                public int Doubled => Metres * 2;
                public int Kilometres { get => Metres / 1000; set => Metres = value * 1000; }
                public static int Made { get; set; }
            }
            """);

        AssertCompiles(result);
        Assert.Empty(result.CompilationDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Contains("writer.Put(Metres);", Generated(result));
        Assert.DoesNotContain("Kilometres", Generated(result));
    }

    [Theory]
    [InlineData("{ get; set; }")]
    [InlineData("{ get; }")]
    [InlineData("{ get; init; }")]
    public void An_auto_property_that_is_not_partial_is_the_one_error(string accessors)
    {
        var result = RunCommon($$"""
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            [GameEvent(Replication.Anyone, Scope = EventScope.Global)]
            public partial struct HalfwayEvent
            {
                public int Old {{accessors}}
                public partial int New { get; set; }
            }
            """);

        var error = Assert.Single(result.CompilationDiagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Equal("NEVT017", error.Id);
        Assert.Contains("'HalfwayEvent.Old'", error.GetMessage());
        AssertCompiles(result);
    }

    /// <summary>An event of the former attribute keeps its own storage, and every member with a setter is sent.</summary>
    [Fact]
    public void Plain_members_under_the_former_attribute_are_sent_without_a_data_struct()
    {
        var result = RunCommon("""
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            [NetworkedEvent(EventScope.Server, Policy.SubjectOwner)]
            public partial struct FormerEvent
            {
                [Subject] public Hero Who { get; set; }
                public int Metres { get; set; }
                public int Kilometres { get => Metres / 1000; set => Metres = value * 1000; }
                public int Made { get; }
            }
            """);
        var generated = Generated(result);

        AssertCompiles(result);
        Assert.Empty(FieldsOf(result, "FormerEvent").Where(field => !field.StartsWith('<')));
        Assert.Null(result.OutputCompilation.GetTypeByMetadataName("Other.Common.FormerEventData"));
        Assert.Contains($"{EntitySerialization}.Write(writer, Who, \"Who\");", generated);
        Assert.Contains("writer.Put(Metres);", generated);
        Assert.Contains("writer.Put(Kilometres);", generated);
        Assert.DoesNotContain("writer.Put(Made);", generated);
        Assert.Contains("Metres = readMetres,", generated);
    }

    [Fact]
    public void An_event_of_the_former_attribute_may_go_partial_one_member_at_a_time()
    {
        var result = RunCommon("""
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            [NetworkedEvent(EventScope.Global, Policy.Anyone)]
            public partial struct FormerEvent
            {
                public int First { get; set; }
                public partial int Second { get; set; }
            }
            """);
        var generated = Generated(result);

        AssertCompiles(result);
        Assert.DoesNotContain("_data.First", generated);
        Assert.Contains("get => _data.Second;", generated);
        Assert.True(
            generated.IndexOf("writer.Put(First);", StringComparison.Ordinal)
            < generated.IndexOf("writer.Put(Second);", StringComparison.Ordinal));
    }

    /// <summary>The author's own implementation stores the value, so nothing is generated for it, and it is sent as a plain property is.</summary>
    [Fact]
    public void A_partial_member_implemented_by_hand_under_the_former_attribute_is_sent()
    {
        var result = RunCommon("""
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            public static class Scale { public static int Metres; }
            [NetworkedEvent(EventScope.Global, Policy.Anyone)]
            public partial struct FormerEvent
            {
                public partial int Metres { get; set; }
                public partial int Metres { get => Scale.Metres; set => Scale.Metres = value; }
            }
            """);

        AssertCompiles(result);
        Assert.Empty(FieldsOf(result, "FormerEvent"));
        Assert.Contains("writer.Put(Metres);", Generated(result));
        Assert.Contains("Metres = readMetres,", Generated(result));
    }

    /// <summary>Both parts have an attribute, so both are found, and they are one event.</summary>
    [Fact]
    public void An_event_declared_in_two_parts_is_generated_once()
    {
        var result = RunCommon("""
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            public struct SplitEventData { public int Count; }
            [GameEvent(Replication.Anyone, Scope = EventScope.Global)]
            public partial struct SplitEvent { public partial int Count { get; set; } }
            [ExplicitGameEventData(typeof(SplitEventData))]
            public partial struct SplitEvent;
            """, SourceGeneratorTestHelper.SdkInternalsAssembly);
        var generated = Generated(result);

        AssertCompiles(result);
        Assert.Contains("private global::Other.Common.SplitEventData _data;", generated);
        Assert.Contains("public const ushort TotalEventCount = 1;", generated);
    }

    [Theory]
    [InlineData("[GameEvent(Replication.Anyone, Scope = EventScope.Global)]", "public partial int Times { get; set; }")]
    [InlineData("[NetworkedEvent(EventScope.Global, Policy.Anyone)]", "public int Times { get; set; }")]
    public void An_event_nested_in_a_type_is_an_error(string declaration, string member)
    {
        var error = Assert.Single(EventErrors($$"""
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            public partial class Bell
            {
                {{declaration}}
                public partial struct RungEvent { {{member}} }
            }
            """));

        Assert.Equal("NEVT030", error.Id);
        Assert.Contains("'RungEvent' is declared inside 'Bell'", error.GetMessage());
    }

    [Theory]
    [InlineData("[GameEvent(Replication.Anyone, Scope = EventScope.Global)]", "only an event's partial properties are sent")]
    [InlineData("[NetworkedEvent(EventScope.Global, Policy.Anyone)]", "only an event's properties are sent")]
    public void A_field_is_told_what_its_attribute_sends(string declaration, string sent)
    {
        var error = Assert.Single(EventErrors($$"""
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            {{declaration}}
            public partial struct FieldedEvent { public int Volume; }
            """));

        Assert.Equal("NEVT015", error.Id);
        Assert.Contains(sent, error.GetMessage());
    }

    /// <summary>A plain property keeps its own value, so the data named beside it would hold nothing.</summary>
    [Fact]
    public void Data_named_for_plain_members_is_an_error()
    {
        var error = Assert.Single(EventErrors("""
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            public struct FormerEventData { public int Count; }
            [NetworkedEvent(EventScope.Global, Policy.Anyone)]
            [ExplicitGameEventData(typeof(FormerEventData))]
            public partial struct FormerEvent { public int Count { get; set; } }
            """, SourceGeneratorTestHelper.SdkInternalsAssembly));

        Assert.Equal("NEVT018", error.Id);
        Assert.Contains("'FormerEvent.Count' is not partial", error.GetMessage());
    }

    /// <summary>The checks that ask for a [Subject] or a [Target] would say it is missing, when it is only not partial yet.</summary>
    [Fact]
    public void A_marked_member_that_is_not_partial_is_the_one_error()
        => Assert.Equal(["NEVT017", "NEVT017"], EventErrors("""
            using ReadyM.SDK.Attributes;
            using ReadyM.SDK.Archetypes.Core;
            namespace Other.Common;
            [GameEvent(Replication.OwnershipBased, Scope = EventScope.Single)]
            public partial struct OldEvent
            {
                [Subject] public Hero Who { get; set; }
                [Target] public Player To { get; set; }
            }
            """).Select(error => error.Id));

    /// <summary>What is generated beside an event is as visible as the event, as beside a shape.</summary>
    [Fact]
    public void An_event_the_mod_keeps_to_itself_compiles()
    {
        var result = RunCommon("""
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            [GameEvent(Replication.OwnershipBased, Scope = EventScope.Server)]
            internal partial struct WhisperedEvent { [Subject] public partial Hero Who { get; set; } }
            """);

        AssertCompiles(result);
        Assert.Contains("internal sealed class WhisperedEventContract", Generated(result));
    }

    [Fact]
    public void A_public_service_can_handle_an_event_the_mod_keeps_to_itself()
        => AssertCompiles(SourceGeneratorTestHelper.RunGenerators(
            [("Bell.cs", """
                using ReadyM.SDK.Attributes;
                namespace Other.Server;
                [GameEvent(Replication.Anyone, Scope = EventScope.Server)]
                internal partial struct RungEvent { public partial int Times { get; set; } }
                [Service]
                public partial class Ringer
                {
                    [EventHandler(Stage.Apply)]
                    internal void Ring(in RungEvent e) { }
                }
                """)],
            [new GameEventContractGenerator(), new GameEventHandlerGenerator()], output, Server));

    private const string ByHand = """
        using Friflo.Engine.ECS;
        using ReadyM.SDK.Attributes;
        namespace Other.Common;
        public struct SwungEventData
        {
            public byte Hard;
            public RawEntity Who;
            public RawEntity At;
            public float Angle;
        }
        [GameEvent(Replication.OwnershipBased, Scope = EventScope.Server)]
        [ExplicitGameEventData(typeof(SwungEventData))]
        public partial struct SwungEvent
        {
            [Subject] public partial Hero Who { get; set; }
            public partial Hero? At { get; set; }
            public partial float Angle { get; set; }
            public partial bool Hard { get; set; }
        }
        """;

    /// <summary>The members are sent in their own order, whatever the order of the fields.</summary>
    [Fact]
    public void Data_written_by_hand_is_used_instead_of_generated()
    {
        var result = RunCommon(ByHand, SourceGeneratorTestHelper.SdkInternalsAssembly);
        var generated = Generated(result);

        AssertCompiles(result);
        Assert.Contains("private global::Other.Common.SwungEventData _data;", generated);
        Assert.DoesNotContain("struct SwungEventData", generated);
        Assert.Contains("get => _world.Read<global::Other.Common.Hero>(_data.Who);", generated);
        Assert.Contains("get => _data.Hard != 0;", generated);
        Assert.True(
            generated.IndexOf("writer.Put(Angle);", StringComparison.Ordinal)
            < generated.IndexOf("writer.Put(Hard);", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("public RawEntity Who;", "", "'SwungEvent.Who'", "field 'Who' of type 'Friflo.Engine.ECS.RawEntity'")]
    [InlineData("public RawEntity At;", "public Hero At;", "'SwungEvent.At'", "field 'At' of type 'Friflo.Engine.ECS.RawEntity'")]
    [InlineData("public byte Hard;", "public bool Hard;", "'SwungEvent.Hard'", "field 'Hard' of type 'byte'")]
    [InlineData("public float Angle;", "public double Angle;", "'SwungEvent.Angle'", "field 'Angle' of type 'float'")]
    [InlineData("public float Angle;", "public float Angle { get; set; }", "'SwungEvent.Angle'", "field 'Angle' of type 'float'")]
    [InlineData("public float Angle;", "public readonly float Angle;", "'SwungEvent.Angle'", "field 'Angle' of type 'float'")]
    [InlineData("public float Angle;", "private float Angle;", "'SwungEvent.Angle'", "field 'Angle' of type 'float'")]
    public void Data_without_a_field_for_a_member_is_the_one_error(string field, string instead, string member, string missing)
    {
        var result = RunCommon(ByHand.Replace(field, instead), SourceGeneratorTestHelper.SdkInternalsAssembly);

        var error = Assert.Single(result.CompilationDiagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Equal("NEVT018", error.Id);
        Assert.Contains(member, error.GetMessage());
        Assert.Contains(missing, error.GetMessage());
        AssertCompiles(result);
    }

    [Fact]
    public void Data_has_to_be_a_struct()
        => Assert.Contains(EventErrors(ByHand.Replace("public struct SwungEventData", "public class SwungEventData"), SourceGeneratorTestHelper.SdkInternalsAssembly),
            error => error.Id == "NEVT018");

    private static IEnumerable<string> FieldsOf(SourceGeneratorTestHelper.GeneratorRunResult result, string name)
        => result.OutputCompilation.GetTypeByMetadataName($"Other.Common.{name}")!.GetMembers().OfType<IFieldSymbol>().Select(field => field.Name);

    // -- the ladder -----------------------------------------------------------------------------------

    [Fact]
    public void A_server_with_handlers_compiles() => AssertCompiles(RunServer());

    [Fact]
    public void A_client_with_handlers_compiles() => AssertCompiles(RunClient());

    /// <summary>
    /// Dispatch takes its handlers as constructor parameters, so a public dispatch over a handler the mod keeps
    /// to itself does not compile. Mods write internal handler classes as a matter of course.
    /// </summary>
    [Fact]
    public void A_handler_the_mod_keeps_to_itself_compiles()
        => AssertCompiles(RunServerWith(InternalHandler));

    [Fact]
    public void The_stages_run_in_their_declared_order()
    {
        var server = Generated(RunServer());

        var validate = server.IndexOf("Check(", StringComparison.Ordinal);
        var filter = server.IndexOf("Soften(", StringComparison.Ordinal);
        var apply = server.IndexOf("Land(", StringComparison.Ordinal);
        var observe = server.IndexOf("Count(", StringComparison.Ordinal);

        Assert.True(validate < filter, "Validate runs before Filter");
        Assert.True(filter < apply, "Filter runs before Apply");
        Assert.True(apply < observe, "Apply runs before Observe");
    }

    private const string TwoValidators = """
        using ReadyM.SDK.Attributes;
        using ReadyM.SDK.Events;
        using Other.Common;

        namespace Other.Server;

        [Service]
        public partial class Rules
        {
            [EventHandler(Stage.Validate)]
            public void CheckRange(in HitEvent e, EventContext ctx) { }

            [EventHandler(Stage.Validate)]
            public void CheckArmour(in HitEvent e, EventContext ctx) { }
        }
        """;

    /// <summary>
    /// A refusal stops the rest of its own stage, not just the stages after it, so the guard belongs between the
    /// handlers rather than only at the end of the stage.
    /// </summary>
    [Fact]
    public void A_refusal_stops_the_rest_of_its_own_stage()
    {
        var server = Generated(RunServerWith(TwoValidators));

        var first = server.IndexOf("CheckRange(", StringComparison.Ordinal);
        var second = server.IndexOf("CheckArmour(", StringComparison.Ordinal);
        var guard = server.IndexOf("context.IsCancelled", first, StringComparison.Ordinal);

        Assert.True(first >= 0 && second > first, "both validators are dispatched");
        Assert.True(guard > first && guard < second, "the refusal is checked before the second validator runs");
    }

    /// <summary>A filter is the only stage that may rewrite the event, so it is the only one taking it by ref.</summary>
    [Fact]
    public void Only_a_filter_is_handed_the_event_by_reference()
    {
        var server = Generated(RunServer());

        Assert.Contains("Soften(ref ", server);
        Assert.Contains("Check(in ", server);
        Assert.Contains("Land(in ", server);
    }

    [Fact]
    public void A_handler_that_takes_the_event_by_ref_outside_filter_is_an_error()
        => AssertServerError("NEVT010", """
            using ReadyM.SDK.Attributes;
            using ReadyM.SDK.Events;
            using Other.Common;
            namespace Other.Server;
            [Service]
            public partial class Rogue
            {
                [EventHandler(Stage.Observe)]
                public void Rewrite(ref HitEvent e, EventContext ctx) { }
            }
            """);

    /// <summary>
    /// One Apply, in the mod that declared the event, is the guideline rather than a rule. More than one compiles,
    /// in one mod or across several; they all run or none do, in no promised order among themselves, and every
    /// Observe runs after the last of them.
    /// </summary>
    [Fact]
    public void Two_apply_handlers_for_one_event_compile()
        => Assert.Empty(RunServer("""
            using ReadyM.SDK.Attributes;
            using ReadyM.SDK.Events;
            using Other.Common;
            namespace Other.Server;
            [Service]
            public partial class First
            {
                [EventHandler(Stage.Apply)]
                public void Land(in HitEvent e) { }
            }
            [Service]
            public partial class Second
            {
                [EventHandler(Stage.Apply)]
                public void AlsoLand(in HitEvent e) { }
            }
            """).CompilationDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));

    /// <summary>
    /// A mod writes the handler, so the generator emits the call: the reason is cast to the declared type on the
    /// way in, which is what makes a switch over it exhaustive.
    /// </summary>
    [Fact]
    public void A_rejected_handler_is_handed_the_reject_type_the_event_declared()
    {
        var server = Generated(RunServer());

        Assert.Contains("Refused(in networkEvent, ", server);
        Assert.Contains("global::Other.Common.HitReject", server);
    }

    [Fact]
    public void A_rejected_handler_whose_reason_is_the_wrong_type_is_an_error()
        => AssertServerError("NEVT011", """
            using ReadyM.SDK.Attributes;
            using ReadyM.SDK.Events;
            using Other.Common;
            namespace Other.Server;
            [Service]
            public partial class Rogue
            {
                [EventHandler(Stage.Rejected)]
                public void Refused(in HitEvent e, int reason, EventContext ctx) { }
            }
            """);

    [Fact]
    public void A_rejected_handler_for_an_event_that_declared_no_reject_type_is_an_error()
        => AssertServerError("NEVT012", """
            using ReadyM.SDK.Attributes;
            using ReadyM.SDK.Events;
            using Other.Common;
            namespace Other.Server;
            [Service]
            public partial class Rogue
            {
                [EventHandler(Stage.Rejected)]
                public void Refused(in AuditEvent e, int reason, EventContext ctx) { }
            }
            """);

    [Fact]
    public void Skipping_the_raising_client_outside_apply_is_an_error()
        => AssertClientError("NEVT013", """
            using ReadyM.SDK.Attributes;
            using ReadyM.SDK.Events;
            using Other.Common;
            namespace Other.Client;
            [Service]
            public partial class Rogue
            {
                [EventHandler(Stage.Observe, SkipOnRaisingClient = true)]
                public void Count(in HitEvent e, EventContext ctx) { }
            }
            """);

    [Fact]
    public void An_apply_that_skips_the_raising_client_runs_only_elsewhere()
    {
        var client = Generated(RunClientWith("""
            using ReadyM.SDK.Attributes;
            using Other.Common;
            namespace Other.Client;
            [Service]
            public partial class HitView
            {
                [EventHandler(Stage.Apply, SkipOnRaisingClient = true)]
                public void Play(in HitEvent e) { }
            }
            """));

        Assert.Contains("if (!context.IsRaisingClient)", client);
    }

    [Fact]
    public void An_after_constraint_orders_one_mod_behind_another()
        => Assert.Contains("Other.Scoreboard", Generated(RunClient()));

    // -- which machine runs what ----------------------------------------------------------------------

    [Fact]
    public void A_local_event_can_never_be_rejected_on_the_client()
        => AssertClientError("NEVT020", """
            using ReadyM.SDK.Attributes;
            using ReadyM.SDK.Events;
            namespace Other.Client;
            [GameEvent(Replication.None)]
            public partial struct LocalEvent;
            [Service]
            public partial class Eager
            {
                [EventHandler(Stage.Rejected)]
                public void Refused(in LocalEvent e, EventContext ctx) { }
            }
            """);

    [Fact]
    public void A_validate_handler_in_a_client_project_is_an_error()
        => AssertClientError("NEVT020", """
            using ReadyM.SDK.Attributes;
            using ReadyM.SDK.Events;
            using Other.Common;
            namespace Other.Client;
            [Service]
            public partial class Eager
            {
                [EventHandler(Stage.Validate)]
                public void Check(in HitEvent e, EventContext ctx) { }
            }
            """);

    [Fact]
    public void A_filter_handler_in_a_client_project_is_an_error()
        => AssertClientError("NEVT020", """
            using ReadyM.SDK.Attributes;
            using ReadyM.SDK.Events;
            using Other.Common;
            namespace Other.Client;
            [Service]
            public partial class Eager
            {
                [EventHandler(Stage.Filter)]
                public void Soften(ref HitEvent e, EventContext ctx) { }
            }
            """);

    // -- what the contract says about the event --------------------------------------------------------

    private const string Contract = "global::ReadyM.SDK.Events.INetworkedEventContract";

    private const string Handlers = "global::ReadyM.SDK.Events.IGameEventHandlers";

    private const string Attributes = "global::ReadyM.SDK.Attributes";

    private const string Handle = "global::ReadyM.SDK.Entities.EntityHandle";

    /// <summary>Nothing outside a mod calls its handlers, so a mod is free to keep the class to itself.</summary>
    private const string InternalHandler = """
        using ReadyM.SDK.Attributes;
        using ReadyM.SDK.Events;
        using Other.Common;

        namespace Other.Server;

        [Service]
        internal sealed partial class Bookkeeper
        {
            [EventHandler(Stage.Apply)]
            public void Note(in HitEvent e) { }
        }
        """;

    /// <summary>Kept apart from the shared events so adding it cannot shift what the other tests read.</summary>
    private const string OpenEvent = """
        using ReadyM.SDK.Attributes;

        namespace Other.Common;

        [GameEvent(Replication.Anyone, Scope = EventScope.Global)]
        public partial struct ShoutEvent
        {
            public partial int Line { get; set; }
        }
        """;

    private const string OpenClientHandler = """
        using ReadyM.SDK.Attributes;
        using ReadyM.SDK.Events;
        using Other.Common;

        namespace Other.Client;

        [Service]
        public partial class Listener
        {
            [EventHandler(Stage.Observe)]
            public void Heard(in ShoutEvent e) { }

        }
        """;

    /// <summary>
    /// One contract per event, in the project that declares it, rather than one per mod that handles it.
    /// That is what lets the coordinator ask the policy once and send the event out once however many mods
    /// are listening; a contract per mod would be back to a fan-out per mod.
    /// </summary>
    [Fact]
    public void Each_declared_event_gets_one_contract()
    {
        var common = Generated(RunCommon());

        Assert.Contains($"public sealed class HitEventContract : {Contract}<global::Other.Common.HitEvent>", common);
        Assert.Contains($"public sealed class AuditEventContract : {Contract}<global::Other.Common.AuditEvent>", common);
        Assert.Contains($"public sealed class WhisperEventContract : {Contract}<global::Other.Common.WhisperEvent>", common);
    }

    /// <summary>
    /// The code comes from the manifest the mod's Common project generated, shifted by the block the host
    /// gave that mod, so two mods loaded together never collide.
    /// </summary>
    [Fact]
    public void The_contract_carries_the_events_code()
        => Assert.Contains(
            "        => global::Other.Common.NetworkedEventManifest.HitEventCode + global::Other.Common.NetworkedEventManifest.Offset;",
            Generated(RunCommon()));

    [Fact]
    public void The_contract_carries_the_scope_the_event_was_declared_with()
    {
        var common = Generated(RunCommon());

        Assert.Contains($"public {Attributes}.EventScope Scope => {Attributes}.EventScope.Cell;", common);
        Assert.Contains($"public {Attributes}.EventScope Scope => {Attributes}.EventScope.Server;", common);
        Assert.Contains($"public {Attributes}.EventScope Scope => {Attributes}.EventScope.Single;", common);
    }

    /// <summary>
    /// The subject the policy is checked against and a scoped audience is read from, as a handle, so the
    /// server's checks need nothing generated per shape.
    /// </summary>
    [Fact]
    public void The_contract_carries_the_subject_as_a_handle()
        => Assert.Contains($"=> {Handle}.Of(networkEvent.Attacker);", Generated(RunCommon()));

    [Fact]
    public void A_single_scoped_event_names_the_player_it_goes_to()
        => Assert.Contains("=> networkEvent.To.PlayerId;", Generated(RunCommon()));

    /// <summary>An event that goes to an audience has no one player, and says so rather than guessing one.</summary>
    [Fact]
    public void An_event_that_is_not_single_scoped_names_no_player()
        => Assert.Contains("=> global::ReadyM.Api.Idents.PlayerId.Invalid;", Generated(RunCommon()));

    /// <summary>
    /// By name, not by ordinal. A generator cannot reference the SDK, so it mirrors Replication; emitting the
    /// number would silently re-point every declaration the moment a member is inserted into the real enum.
    /// </summary>
    [Fact]
    public void The_replication_is_emitted_by_name_so_reordering_the_enum_cannot_change_it()
    {
        var common = Generated(RunCommon());

        Assert.Contains($"public {Attributes}.Replication Replication => {Attributes}.Replication.OwnershipBased;", common);
        Assert.DoesNotContain($"({Attributes}.Replication)", common);
    }

    [Fact]
    public void An_event_anyone_may_raise_says_so_in_its_contract()
        => Assert.Contains(
            $"public {Attributes}.Replication Replication => {Attributes}.Replication.Anyone;",
            Generated(RunCommon(OpenEvent)));

    // -- what goes on the wire ------------------------------------------------------------------------

    /// <summary>
    /// A refusal is not the event: the origin is owed the reason and the mod that gave it. The reason gets a
    /// presence byte because an event may name a reject type and still be refused without one, by the policy
    /// or by a bare Cancel().
    /// </summary>
    [Fact]
    public void A_refusal_carries_its_reason_and_reads_back_without_one()
    {
        var common = Generated(RunCommon());

        Assert.Contains("if (reason is global::Other.Common.HitReject given)", common);
        Assert.Contains("writer.Put((byte)1);", common);
        Assert.Contains("writer.Put((byte)0);", common);
        Assert.Contains("=> reader.GetByte() == 1 ? (global::Other.Common.HitReject)reader.GetInt()", common);
    }

    /// <summary>An event that named no reject type is refused bare, so there is nothing to write or read.</summary>
    [Fact]
    public void An_event_with_no_reject_type_carries_no_reason()
        => Assert.Contains("public object? ReadReason(NetDataReader reader, in global::ReadyM.Api.Multiplayer.Serialization.NetworkSerializationContext context) => null;", Generated(RunCommon()));

    /// <summary>
    /// Reading needs the world and writing does not, so the event serializes itself and the contract reads
    /// it back. One reader per event rather than one per mod: two mods reading the same bytes differently is
    /// not a failure anything would report.
    /// </summary>
    [Fact]
    public void The_contract_reads_the_event_back_off_the_wire()
    {
        var common = Generated(RunCommon());

        Assert.Contains("public bool TryRead(global::ReadyM.SDK.Events.INetworkedEventEntityReader entities,", common);
        Assert.Contains("entities.TryRead<", common);
        Assert.Contains("(reader, out var readAttacker, \"HitEvent\", \"Attacker\")", common);
    }

    // -- what a mod generates -------------------------------------------------------------------------

    /// <summary>
    /// A mod emits handlers and nothing else. It used to emit a dispatcher of its own, which subscribed,
    /// checked the policy and fanned out, so two mods on one event did all three twice.
    /// </summary>
    [Fact]
    public void A_mod_emits_a_handler_set_and_no_dispatcher_of_its_own()
    {
        foreach (var generated in new[] { Generated(RunServer()), Generated(RunClient()) })
        {
            Assert.Contains($") : {Handlers}<global::Other.Common.HitEvent>", generated);
            Assert.DoesNotContain("NetworkedEventDispatchBase", generated);
            Assert.DoesNotContain("FanOut", generated);
            Assert.DoesNotContain("ServerNetworkedEventPolicy", generated);
        }
    }

    /// <summary>
    /// One stage at a time, so the coordinator can finish a stage across every mod before the next starts.
    /// A case per stage is what makes another mod's Validate able to refuse what this one would apply.
    /// </summary>
    [Fact]
    public void A_handler_set_runs_one_stage_at_a_time()
    {
        var server = Generated(RunServer());

        Assert.Contains($"public void Run({Attributes}.Stage stage, ref global::Other.Common.HitEvent networkEvent,", server);
        Assert.Contains($"case {Attributes}.Stage.Validate:", server);
        Assert.Contains($"case {Attributes}.Stage.Rejected:", server);
    }

    /// <summary>The two stages that always run on the server are not emitted where they could never fire.</summary>
    [Fact]
    public void A_client_handler_set_has_no_server_only_stages()
    {
        var client = Generated(RunClient());

        Assert.Contains($"case {Attributes}.Stage.Apply:", client);
        Assert.DoesNotContain($"case {Attributes}.Stage.Validate:", client);
        Assert.DoesNotContain($"case {Attributes}.Stage.Filter:", client);
    }

    /// <summary>A mod with nothing to run on a refusal emits no case for one.</summary>
    [Fact]
    public void A_mod_with_no_rejected_handler_emits_no_rejected_case()
        => Assert.DoesNotContain(
            $"case {Attributes}.Stage.Rejected:", Generated(RunClientWith(OpenClientHandler, OpenEvent)));

    /// <summary>
    /// A refusal may carry no reason, by the policy or by a bare Cancel(), and a handler that asked for one
    /// has nothing to be handed. Casting null to the declared enum would throw rather than refuse.
    /// </summary>
    [Fact]
    public void A_rejected_handler_runs_only_where_there_is_a_reason_to_hand_it()
        => Assert.Contains(
            "if (context.CancellationReason is global::Other.Common.HitReject reason0)", Generated(RunServer()));

    /// <summary>Both declare into the registry the SDK hands them, and run only when it calls them.</summary>
    [Fact]
    public void An_assembly_declares_its_events_and_handlers_into_the_registry_it_is_given()
    {
        var common = Generated(RunCommon());
        var server = Generated(RunServer());

        Assert.Contains(
            "public static void DeclareAll(global::ReadyM.SDK.Events.INetworkedEventRegistry registry)", common);
        Assert.Contains(
            "registry.Declare<global::Other.Common.HitEvent>(new global::Other.Common.HitEventContract());", common);
        Assert.Contains(
            "public static void DeclareAll(global::ReadyM.SDK.Events.INetworkedEventRegistry registry)", server);
        Assert.Contains("registry.AddHandlers<", server);
        Assert.DoesNotContain("ModuleInitializer", common.Substring(common.IndexOf("NetworkedEventDeclarations")));
    }

    [Fact]
    public void A_handler_set_says_which_side_it_belongs_to()
    {
        Assert.Contains("global::ReadyM.Api.Multiplayer.RPC.RpcSide.Server", Generated(RunServer()));
        Assert.Contains("global::ReadyM.Api.Multiplayer.RPC.RpcSide.Client", Generated(RunClient()));
    }

    // -- a mod written before the names of today ------------------------------------------------------

    /// <summary>It builds as it is, on both sides, and is told what to write instead.</summary>
    [Fact]
    public void A_mod_that_knows_only_the_former_names_builds_with_obsolete_warnings_only()
    {
        const string events = """
            using ReadyM.Api.Idents;
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            public enum HitReject { OutOfRange, Invulnerable }
            [NetworkedEvent(EventScope.Area, Policy.SubjectOwner, Reject = typeof(HitReject))]
            public partial struct HitEvent { [Subject] public Hero Attacker { get; set; } }
            [NetworkedEvent(EventScope.Server, Policy.Anyone)]
            public partial struct ShoutEvent { public int Volume { get; set; } }
            [NetworkedEvent(EventScope.Global, Policy.ServerAuthoritative)]
            public partial struct GongEvent { public int Hour { get; set; } }
            [NetworkedEvent(EventScope.Server, Policy.AreaMaster)]
            public partial struct RainEvent { [Area] public FullAreaId Where { get; set; } }
            [NetworkedEvent(EventScope.Server, Policy.CellMaster)]
            public partial struct DripEvent { [Cell] public FullCellId Where { get; set; } }
            """;

        const string server = """
            using ReadyM.Api.Idents;
            using ReadyM.SDK.Attributes;
            using ReadyM.SDK.Events;
            using ReadyM.SDK.Server.Events;
            using Other.Common;
            namespace Other.Server;
            [Service]
            public partial class Ringer(INetworkedEvents events, IServerNetworkedEvents server)
            {
                private readonly INetworkedEvents _passedOn = server;
                public void Ring(PlayerId player)
                {
                    events.Raise(new GongEvent { Hour = 1 });
                    _passedOn.Raise(networkEvent: new GongEvent { Hour = 2 });
                    server.RaiseAs(player, networkEvent: new ShoutEvent { Volume = 1 });
                    server.RaiseIn(DimensionId.Main, networkEvent: new GongEvent { Hour = 3 });
                }
                [EventHandler(Stage.Validate)]
                public void Check(in HitEvent e, EventContext ctx) => ctx.Cancel(HitReject.OutOfRange);
            }
            """;

        const string client = """
            using ReadyM.SDK.Attributes;
            using ReadyM.SDK.Client.Events;
            using ReadyM.SDK.Events;
            using Other.Common;
            namespace Other.Client;
            [Service]
            public partial class Shouter(INetworkedEvents events, IClientNetworkedEvents client)
            {
                private readonly INetworkedEvents _passedOn = client;
                private INetworkedEventRaise? _last;
                public void Shout()
                {
                    events.Raise(new ShoutEvent { Volume = 1 });
                    _passedOn.Raise(networkEvent: new ShoutEvent { Volume = 2 });
                    _last = client.Raise(networkEvent: new ShoutEvent { Volume = 3 }).Predicting(() => { }).Rollback(() => { });
                }
                [EventHandler(Stage.Rejected)]
                public void Refused(in HitEvent e, HitReject reason, EventContext ctx) => _last = null;
            }
            """;

        Assert.Equal(["NetworkedEventAttribute", "Policy"], ObsoleteIn(RunCommon(events)));
        Assert.Equal(["INetworkedEvents", "IServerNetworkedEvents"], ObsoleteIn(RunServerWith(server, events)));
        Assert.Equal(["IClientNetworkedEvents", "INetworkedEvents"], ObsoleteIn(RunClientWith(client, events)));
    }

    /// <summary>The names the compiler calls obsolete, when it says nothing else of the mod's own code or of what is generated for it.</summary>
    private static string[] ObsoleteIn(SourceGeneratorTestHelper.GeneratorRunResult result)
    {
        // CS1701 is about the versions of the assemblies the test runs with
        var said = result.OutputDiagnostics.Concat(result.CompilationDiagnostics)
            .Where(d => d.Severity >= DiagnosticSeverity.Warning && d.Id != "CS1701").ToList();

        Assert.All(said, d => Assert.True(d.Id == "CS0618", d.ToString()));

        return [.. said.Select(d => d.GetMessage().Split('\'')[1]).Distinct().Order(StringComparer.Ordinal)];
    }

    // -- helpers --------------------------------------------------------------------------------------

    private static void AssertCompiles(SourceGeneratorTestHelper.GeneratorRunResult result)
        => Assert.Empty(result.OutputDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));

    private static string Generated(SourceGeneratorTestHelper.GeneratorRunResult result)
        => string.Concat(result.GeneratedSyntaxTrees.Select(tree => tree.ToString())).Replace("\r\n", "\n");

    /// <summary>An event with a subject, and with the place given.</summary>
    private static string Placed(string declaration, string place = "") => $$"""
        using ReadyM.Api.Idents;
        using ReadyM.SDK.Attributes;
        namespace Other.Common;
        public enum HitReject { OutOfRange, Invulnerable }
        {{declaration}}
        public partial struct PlacedEvent
        {
            [Subject] public partial Hero Who { get; set; }
            {{place}}
        }
        """;

    private IEnumerable<Diagnostic> EventErrors(string events, string assemblyName = "Other.Common")
        => RunCommon(events, assemblyName).CompilationDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Error);

    private void AssertError(string id, string events)
    {
        var diagnostics = RunCommon(events).CompilationDiagnostics;

        Assert.Contains(diagnostics, d => d.Id == id && d.Severity == DiagnosticSeverity.Error);
    }

    private void AssertNoError(string events)
        => Assert.Empty(RunCommon(events).CompilationDiagnostics
            .Where(d => d.Severity == DiagnosticSeverity.Error));

    private void AssertServerError(string id, string handlers)
    {
        var diagnostics = RunServer(handlers).CompilationDiagnostics;

        Assert.Contains(diagnostics, d => d.Id == id && d.Severity == DiagnosticSeverity.Error);
    }

    private void AssertClientError(string id, string handlers)
    {
        var diagnostics = RunClient(handlers).CompilationDiagnostics;

        Assert.Contains(diagnostics, d => d.Id == id && d.Severity == DiagnosticSeverity.Error);
    }

    /// <summary>The mod's Common project, where the events and the shapes they name live together.</summary>
    private SourceGeneratorTestHelper.GeneratorRunResult RunCommon(string events = Events, string assemblyName = "Other.Common")
        => SourceGeneratorTestHelper.RunGenerators(
            [("Shapes.cs", Shapes), ("Events.cs", events)],
            [new ArchetypeGenerator(), new ArchetypeMixinGenerator(), new GameEventContractGenerator()],
            output, Common,
            assemblyName: assemblyName);

    private SourceGeneratorTestHelper.GeneratorRunResult RunServer(string handlers = ServerHandlers)
        => RunServerWith(handlers);

    private SourceGeneratorTestHelper.GeneratorRunResult RunServerWith(string handlers, string events = Events)
        => SourceGeneratorTestHelper.RunGenerators(
            [("Referee.cs", handlers)], [new GameEventHandlerGenerator()], output, Server,
            alsoReferenceMetadata: [RunCommon(events).OutputCompilation.ToMetadataReference()]);

    private SourceGeneratorTestHelper.GeneratorRunResult RunClient(string handlers = ClientHandlers)
        => RunClientWith(handlers);

    private SourceGeneratorTestHelper.GeneratorRunResult RunClientWith(string handlers, string events = Events)
        => SourceGeneratorTestHelper.RunGenerators(
            [("HitView.cs", handlers)], [new GameEventHandlerGenerator()], output, Client,
            alsoReferenceMetadata: [RunCommon(events).OutputCompilation.ToMetadataReference()],
            withoutReferences: AsAClientMod);
}
