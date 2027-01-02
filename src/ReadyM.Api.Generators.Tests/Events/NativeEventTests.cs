using System.Reflection;
using Microsoft.CodeAnalysis;
using ReadyM.Api.Generators.Archetypes;
using Xunit;

namespace ReadyM.Api.Generators.Tests.Events;

/// <summary>Local events, and events the game takes part in: which way they go, and the data the game reads.</summary>
public class NativeEventTests(ITestOutputHelper output)
{
    private static readonly Assembly[] Common =
    [
        typeof(Api.Multiplayer.ComponentWriteContext).Assembly,
        typeof(SDK.Attributes.GameEventAttribute).Assembly
    ];

    /// <summary>Puts an event over the struct C++ has a twin of.</summary>
    private const string OverData = "[ExplicitGameEventData(typeof(RungEventData))]";

    private const string Shapes = """
        using ReadyM.SDK.Attributes;
        namespace Other.Common;
        [Archetype]
        public readonly partial struct Hero { }
        [Archetype(Networked = false)]
        public readonly partial struct Prop { }
        """;

    // -- which way it goes ----------------------------------------------------------------------------

    [Theory]
    [InlineData("None", null, "IAlwaysPropagates")]
    [InlineData("None", "AllDirections", "IAlwaysPropagates")]
    [InlineData("None", "GameToEcs", "IAlwaysPropagatesToEcsOnly")]
    [InlineData("None", "EcsToGame", "IAlwaysPropagatesToGameOnly")]
    [InlineData("None", "OwnershipBased", "IOwnershipBased")]
    [InlineData("Anyone", null, "IAlwaysPropagates")]
    [InlineData("Anyone", "AllDirections", "IAlwaysPropagates")]
    [InlineData("Anyone", "GameToEcs", "IAlwaysPropagatesToEcsOnly")]
    [InlineData("Anyone", "EcsToGame", "IAlwaysPropagatesToGameOnly")]
    [InlineData("ServerAuthoritative", null, "IAlwaysPropagatesToGameOnly")]
    [InlineData("ServerAuthoritative", "EcsToGame", "IAlwaysPropagatesToGameOnly")]
    [InlineData("OwnershipBased", null, "IOwnershipBased")]
    [InlineData("OwnershipBased", "OwnershipBased", "IOwnershipBased")]
    public void The_data_has_the_tag_of_the_propagation(string replication, string? propagation, string tag)
    {
        AssertBuilds(Run(Native(replication, propagation, tag)));

        var another = tag == "IOwnershipBased" ? "IAlwaysPropagates" : "IOwnershipBased";
        foreach (var tags in new[] { "System.IDisposable", another, $"{tag}, {another}" })
            AssertOnlyError("NEVT029", $"so 'Other.Common.RungEventData' has to implement {tag}", Native(replication, propagation, tags));
    }

    [Theory]
    [InlineData("Anyone", "OwnershipBased", "Write Replication.OwnershipBased")]
    [InlineData("ServerAuthoritative", "AllDirections", "always goes Propagation.EcsToGame. Remove the Propagation")]
    [InlineData("ServerAuthoritative", "GameToEcs", "always goes Propagation.EcsToGame. Remove the Propagation")]
    [InlineData("ServerAuthoritative", "OwnershipBased", "always goes Propagation.EcsToGame. Remove the Propagation")]
    [InlineData("OwnershipBased", "AllDirections", "always goes Propagation.OwnershipBased. Remove the Propagation")]
    [InlineData("OwnershipBased", "GameToEcs", "always goes Propagation.OwnershipBased. Remove the Propagation")]
    [InlineData("OwnershipBased", "EcsToGame", "always goes Propagation.OwnershipBased. Remove the Propagation")]
    public void A_propagation_the_replication_does_not_allow_is_an_error(string replication, string propagation, string instead)
        => AssertOnlyError("NEVT025", instead, Native(replication, propagation));

    [Fact]
    public void A_propagation_without_a_name_is_an_error()
        => AssertOnlyError("NEVT025", "says (Propagation)42", Declared("[GameEvent(Replication.None, Propagation = (Propagation)42)] " + OverData));

    [Theory]
    [InlineData("")]
    [InlineData(", Propagation = Propagation.AllDirections")]
    [InlineData(", Propagation = Propagation.GameToEcs")]
    [InlineData(", Propagation = Propagation.EcsToGame")]
    [InlineData(", Propagation = Propagation.OwnershipBased")]
    public void A_native_event_of_the_master_client_is_an_error(string propagation)
        => AssertOnlyError("NEVT026", "raise the networked event from a local event that the game takes part in", Declared(
            $"[GameEvent(Replication.MasterClientBased, Scope = EventScope.Server{propagation})] {OverData}",
            "[Area] public partial FullAreaId Where { get; set; }"));

    [Theory]
    [InlineData("Policy.AreaMaster", "[Area] public partial FullAreaId Where { get; set; }")]
    [InlineData("Policy.CellMaster", "[Cell] public partial FullCellId In { get; set; }")]
    public void A_native_event_of_a_former_master_policy_is_an_error(string policy, string place)
        => AssertOnlyError("NEVT026", $"'RungEvent' says {policy}", Declared($"[NetworkedEvent(EventScope.Global, {policy})] {OverData}", place));

    [Theory]
    [InlineData("[GameEvent(Replication.None, Propagation = Propagation.AllDirections)]")]
    [InlineData("[GameEvent(Replication.None, Propagation = Propagation.OwnershipBased)]")]
    [InlineData("[GameEvent(Replication.Anyone, Scope = EventScope.Global, Propagation = Propagation.GameToEcs)]")]
    [InlineData("[GameEvent(Replication.OwnershipBased, Scope = EventScope.Global, Propagation = Propagation.OwnershipBased)]")]
    public void A_propagation_without_data_the_game_reads_is_an_error(string declaration)
        => AssertOnlyError("NEVT027", "or remove the Propagation", Declared(declaration));

    [Theory]
    [InlineData("[GameEvent(Replication.Anyone, Scope = EventScope.Server)]", "State Propagation = Propagation.GameToEcs, or another Scope")]
    [InlineData("[GameEvent(Replication.Anyone, Scope = EventScope.Server, Propagation = Propagation.AllDirections)]", "State Propagation = Propagation.GameToEcs, or another Scope")]
    [InlineData("[GameEvent(Replication.Anyone, Scope = EventScope.Server, Propagation = Propagation.EcsToGame)]", "State Propagation = Propagation.GameToEcs, or another Scope")]
    [InlineData("[GameEvent(Replication.ServerAuthoritative, Scope = EventScope.Server)]", "State another Scope")]
    [InlineData("[NetworkedEvent(EventScope.Server, Policy.Anyone)]", "Declare it with [GameEvent] and state Propagation = Propagation.GameToEcs, or state another Scope")]
    public void A_native_event_for_the_server_has_to_come_from_the_game(string declaration, string instead)
        => AssertOnlyError("NEVT028", instead, Declared(declaration + OverData));

    [Theory]
    [InlineData("[GameEvent(Replication.Anyone, Scope = EventScope.Server, Propagation = Propagation.GameToEcs)]", "IAlwaysPropagatesToEcsOnly")]
    [InlineData("[GameEvent(Replication.OwnershipBased, Scope = EventScope.Server)]", "IOwnershipBased")]
    public void A_native_event_the_game_reports_may_go_to_the_server(string declaration, string tag)
        => AssertBuilds(Run(Declared(declaration + OverData, tags: tag)));

    [Fact]
    public void A_native_event_of_the_former_attribute_is_the_one_of_the_equal_game_event()
        => Assert.Equal(
            Generated(Run(Declared("[GameEvent(Replication.OwnershipBased, Scope = EventScope.Area)]" + OverData, tags: "IOwnershipBased"))),
            Generated(Run(Declared("[NetworkedEvent(EventScope.Area, Policy.SubjectOwner)]" + OverData, tags: "IOwnershipBased"))));

    // -- the data the game reads ----------------------------------------------------------------------

    /// <summary>C++ has a twin of this one struct, so nothing is generated beside it or converted into it.</summary>
    [Fact]
    public void The_event_is_a_shape_over_the_one_struct_the_game_reads()
    {
        var result = Run("""
            using System.Numerics;
            using Friflo.Engine.ECS;
            using ReadyM.Api.Attributes;
            using ReadyM.Api.Idents;
            using ReadyM.Api.Mapping.Tags;
            using ReadyM.SDK.Archetypes.Core;
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            public enum Posture : byte { Sitting, Lying }
            [NativeEvent]
            public struct RungEventData : IOwnershipBased
            {
                public RawEntity Who;
                public RawEntity Beside;
                public RawEntity To;
                public RawEntity Where;
                public byte Hard;
                public Vector3 At;
                public Posture Posture;
                public AreaId Area;
            }
            [GameEvent(Replication.OwnershipBased, Scope = EventScope.Single)]
            [ExplicitGameEventData(typeof(RungEventData))]
            public partial struct RungEvent
            {
                [Subject] public partial Hero Who { get; set; }
                public partial Hero? Beside { get; set; }
                [Target] public partial Player To { get; set; }
                public partial Area Where { get; set; }
                public partial bool Hard { get; set; }
                public partial Vector3 At { get; set; }
                public partial Posture Posture { get; set; }
                public partial AreaId Area { get; set; }
            }
            """);

        AssertBuilds(result);
        Assert.Contains("private global::Other.Common.RungEventData _data;", Generated(result));
        Assert.Equal(["Other.Common.RungEvent", "Other.Common.RungEventContract", "Other.Common.RungEventData"], NamedLike(result, "RungEvent"));
    }

    [Fact]
    public void An_event_without_members_may_have_data_the_game_reads()
        => AssertBuilds(Run("""
            using ReadyM.Api.Attributes;
            using ReadyM.Api.Mapping.Tags;
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            [NativeEvent]
            public struct RungEventData : IAlwaysPropagates;
            [GameEvent(Replication.None)]
            [ExplicitGameEventData(typeof(RungEventData))]
            public partial struct RungEvent;
            """));

    [Theory]
    [InlineData("string", "string")]
    [InlineData("int?", "int?")]
    [InlineData("bool", "bool")]
    [InlineData("char", "char")]
    [InlineData("decimal", "decimal")]
    [InlineData("Flags", "Other.Common.Flags")]
    [InlineData("Wrapped", "Other.Common.Wrapped")]
    [InlineData("(int, int)", "(int, int)")]
    [InlineData("Moved", "Other.Common.Moved")]
    public void A_field_the_game_cannot_read_is_an_error(string type, string named)
        => AssertOnlyError("NEVT019", $"'Other.Common.RungEventData.Odd' is '{named}', which C++ cannot read", OddField(OverData, type));

    [Fact]
    public void Data_in_automatic_layout_is_an_error()
        => AssertOnlyError("NEVT019", "'Other.Common.RungEventData' has automatic layout", OddField(OverData, "int")
            .Replace("[NativeEvent]", "[NativeEvent] [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]"));

    [Fact]
    public void Data_the_game_does_not_read_may_hold_anything()
        => AssertBuilds(Run(OddField(OverData, "string").Replace("[NativeEvent]", "").Replace(" : IAlwaysPropagates", "")));

    /// <summary>A tag says how C++ and the ECS hand the event to each other, so the mark was forgotten.</summary>
    [Theory]
    [InlineData("[GameEvent(Replication.OwnershipBased, Scope = EventScope.Area)]", "IOwnershipBased")]
    [InlineData("[GameEvent(Replication.None)]", "IAlwaysPropagates")]
    [InlineData("[GameEvent(Replication.None, Propagation = Propagation.GameToEcs)]", "IAlwaysPropagatesToEcsOnly")]
    public void A_tag_on_data_that_is_not_native_is_an_error(string declaration, string tag)
        => AssertOnlyError("NEVT023", $"'Other.Common.RungEventData' implements {tag}",
            Declared(declaration + OverData, tags: tag).Replace("[NativeEvent]", ""));

    /// <summary>C++ gets no struct for it from the mark of a component.</summary>
    [Fact]
    public void Data_marked_as_a_component_is_not_native()
        => AssertOnlyError("NEVT023", "has no [NativeEvent], so C++ has no struct for it",
            Native("None", "GameToEcs", "IAlwaysPropagatesToEcsOnly").Replace("[NativeEvent]", "[NativeComponent]"));

    /// <summary>The data of an event is in another assembly than its shape when only the game's side has the data.</summary>
    [Fact]
    public void Data_of_a_referenced_assembly_is_native()
    {
        var data = SourceGeneratorTestHelper.RunGenerators(
            [("Data.cs", """
                using ReadyM.Api.Attributes;
                using ReadyM.Api.Mapping.Tags;
                namespace Other.Common;
                [NativeEvent]
                public struct RungEventData : IAlwaysPropagatesToEcsOnly { public int Times; }
                """)],
            [], output, Common, assemblyName: "Other.Host");

        AssertBuilds(SourceGeneratorTestHelper.RunGenerators(
            [("Events.cs", """
                using ReadyM.SDK.Attributes;
                namespace Other.Common;
                [GameEvent(Replication.None, Propagation = Propagation.GameToEcs)]
                [ExplicitGameEventData(typeof(RungEventData))]
                public partial struct RungEvent { public partial int Times { get; set; } }
                """)],
            [new GameEventContractGenerator()], output, Common,
            alsoReferenceMetadata: [data.OutputCompilation.ToMetadataReference()],
            assemblyName: SourceGeneratorTestHelper.SdkInternalsAssembly));
    }

    /// <summary>A local event may keep a field to itself, and here the game would never see it.</summary>
    [Fact]
    public void A_field_of_a_local_native_event_is_an_error()
        => AssertOnlyError("NEVT015", "'RungEvent.Loose' is a field, and only an event's partial properties reach C++",
            Declared("[GameEvent(Replication.None)]" + OverData).Replace("[Subject]", "public int Loose; [Subject]"));

    [Theory]
    [InlineData("[GameEvent(Replication.OwnershipBased, Scope = EventScope.Server)]")]
    [InlineData("[GameEvent(Replication.None, Propagation = Propagation.OwnershipBased)]")]
    public void The_subject_whose_owner_is_asked_may_not_be_nullable(string declaration)
        => AssertOnlyError("NEVT019", "'RungEvent.Who' is the [Subject] whose owner's game reports the event, so it may not be null",
            Declared(declaration + OverData, tags: "IOwnershipBased").Replace("Hero Who", "Hero? Who"));

    [Fact]
    public void A_subject_whose_owner_the_game_does_not_ask_for_may_be_nullable()
        => AssertBuilds(Run(Declared("[GameEvent(Replication.None)]" + OverData).Replace("Hero Who", "Hero? Who")));

    [Fact]
    public void A_propagation_by_the_owner_needs_a_subject()
        => AssertOnlyError("NEVT004", "'RungEvent' says Propagation.OwnershipBased",
            Declared("[GameEvent(Replication.None, Propagation = Propagation.OwnershipBased)]" + OverData, tags: "IOwnershipBased").Replace("[Subject]", ""));

    [Fact]
    public void A_propagation_by_the_owner_needs_a_subject_that_is_an_entity()
        => AssertOnlyError("NEVT004", "'RungEvent.Who' is marked [Subject] but is 'uint'",
            Declared("[GameEvent(Replication.None, Propagation = Propagation.OwnershipBased)]" + OverData, tags: "IOwnershipBased")
                .Replace("Hero Who", "uint Who").Replace("RawEntity Who", "uint Who"));

    // -- what is declared -----------------------------------------------------------------------------

    [Fact]
    public void A_nested_native_event_is_the_one_error()
        => AssertOnlyError("NEVT030", "'RungEvent' is declared inside 'Bell'", """
            using ReadyM.Api.Attributes;
            using ReadyM.Api.Mapping.Tags;
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            [NativeEvent]
            public struct RungEventData : IAlwaysPropagates { public byte Reserved; }
            public static class Bell { [GameEvent(Replication.None)] [ExplicitGameEventData(typeof(RungEventData))] public partial struct RungEvent; }
            """);

    /// <summary>Nothing about sending applies to it, so it may hold what cannot be sent.</summary>
    [Fact]
    public void A_local_event_gets_its_data_and_nothing_to_send_it_with()
    {
        var result = Run("""
            using System.Collections.Generic;
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            [GameEvent(Replication.None)]
            public partial struct RungEvent
            {
                public int Loose;
                [Subject] public partial Hero Who { get; set; }
                public partial Prop Bell { get; set; }
                public partial List<int> Times { get; set; }
            }
            """);

        AssertBuilds(result);
        Assert.Equal(["Who", "Bell", "Times"], TypeOf(result, "RungEventData").GetMembers().OfType<IFieldSymbol>().Select(f => f.Name));
        Assert.Equal("IGameEvent", Assert.Single(TypeOf(result, "RungEvent").Interfaces).Name);
        Assert.NotNull(result.OutputCompilation.GetTypeByMetadataName("ReadyM.SDK.Generated.NetworkedEventDeclarations"));
        foreach (var name in new[] { "Other.Common.RungEventContract", "Other.Common.NetworkedEventManifest" })
            Assert.Null(result.OutputCompilation.GetTypeByMetadataName(name));
    }

    [Fact]
    public void A_local_event_takes_no_code_from_the_ones_that_are_sent()
    {
        var generated = Generated(Run("""
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            [GameEvent(Replication.None)]
            public partial struct LocalEvent { public partial int Times { get; set; } }
            [GameEvent(Replication.Anyone, Scope = EventScope.Global)]
            public partial struct SentEvent { public partial int Times { get; set; } }
            """));

        Assert.Contains("public const ushort TotalEventCount = 1;", generated);
        Assert.DoesNotContain("LocalEventCode", generated);
    }

    [Theory]
    [InlineData("Scope = EventScope.Server", "", "a Scope means nothing on it")]
    [InlineData("Reject = typeof(HitReject)", "", "a Reject means nothing on it")]
    [InlineData("", "[Target] public partial Player To { get; set; }", "a [Target] means nothing on it")]
    [InlineData("Scope = EventScope.Single, Reject = typeof(HitReject)", "[Target] public partial Player To { get; set; }", "a Scope, a Reject and a [Target] mean nothing on it")]
    public void What_only_a_sent_event_has_is_an_error_on_a_local_one(string named, string member, string said)
        => AssertOnlyError("NEVT022", said, Declared($"[GameEvent(Replication.None{(named == "" ? "" : ", " + named)})]", member));

    /// <summary>What a Scope asks for would only be the next thing to remove.</summary>
    [Theory]
    [InlineData("[GameEvent(Replication.None, Scope = EventScope.Single)]")]
    [InlineData("[GameEvent(Replication.None, Scope = EventScope.Area)]")]
    [InlineData("[GameEvent(Replication.None, Scope = EventScope.Cell)]")]
    [InlineData("[GameEvent(Replication.None, Scope = EventScope.Server)]" + OverData)]
    public void A_scope_on_a_local_event_is_the_one_error(string declaration)
        => AssertOnlyError("NEVT022", "a Scope means nothing on it", Declared(declaration).Replace("[Subject]", ""));

    [Theory]
    [InlineData("[Area] public partial FullAreaId Where { get; set; }")]
    [InlineData("[Cell] public partial FullCellId In { get; set; }")]
    public void A_local_event_may_name_its_place(string member)
        => AssertBuilds(Run(Declared("[GameEvent(Replication.None)]", member)));

    [Fact]
    public void A_plain_member_of_a_local_event_is_not_told_about_sending()
    {
        var error = Assert.Single(Errors(Run("""
            using ReadyM.SDK.Attributes;
            namespace Other.Common;
            [GameEvent(Replication.None)]
            public partial struct RungEvent { public int Times { get; set; } }
            """)));

        Assert.Equal("NEVT017", error.Id);
        Assert.DoesNotContain("sent", error.GetMessage());
    }

    // -- helpers --------------------------------------------------------------------------------------

    private static string Native(string replication, string? propagation, string tags = "IAlwaysPropagates")
    {
        var scope = replication == "None" ? "" : ", Scope = EventScope.Area";
        var stated = propagation is null ? "" : $", Propagation = Propagation.{propagation}";

        return Declared($"[GameEvent(Replication.{replication}{scope}{stated})]" + OverData, tags: tags);
    }

    /// <summary>
    /// An event, and beside it its data where the declaration names it with <see cref="OverData"/>. Where it does not,
    /// the struct is left out, as the data generated for the event has the same name.
    /// </summary>
    private static string Declared(string declaration, string member = "", string tags = "IAlwaysPropagates") => $$"""
        using Friflo.Engine.ECS;
        using ReadyM.Api.Attributes;
        using ReadyM.Api.Idents;
        using ReadyM.Api.Mapping.Tags;
        using ReadyM.SDK.Archetypes.Core;
        using ReadyM.SDK.Attributes;
        namespace Other.Common;
        public enum HitReject { OutOfRange, Invulnerable }
        {{(declaration.Contains(OverData) ? DataOf(tags) : "")}}
        {{declaration}}
        public partial struct RungEvent
        {
            [Subject] public partial Hero Who { get; set; }
            {{member}}
        }
        """;

    private static string DataOf(string tags) => $$"""
        [NativeEvent]
        public struct RungEventData : {{tags}} { public RawEntity Who; public FullAreaId Where; public FullCellId In; public void Dispose() { } }
        """;

    private static string OddField(string declaration, string type) => $$"""
        using ReadyM.Api.Attributes;
        using ReadyM.Api.Mapping.Tags;
        using ReadyM.SDK.Attributes;
        namespace Other.Common;
        public struct Flags { public bool Set; }
        public struct Wrapped { public int Count; public Flags Flags; }
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
        public struct Moved { public byte Kind; public int Count; }
        [NativeEvent]
        public struct RungEventData : IAlwaysPropagates { public int Times; public {{type}} Odd; }
        [GameEvent(Replication.None)]
        {{declaration}}
        public partial struct RungEvent { public partial int Times { get; set; } }
        """;

    private static INamedTypeSymbol TypeOf(SourceGeneratorTestHelper.GeneratorRunResult result, string name)
        => result.OutputCompilation.GetTypeByMetadataName($"Other.Common.{name}")!;

    /// <summary>The types of the mod whose names start so, by name.</summary>
    private static string[] NamedLike(SourceGeneratorTestHelper.GeneratorRunResult result, string start)
        => [.. result.OutputCompilation.GetSymbolsWithName(name => name.StartsWith(start), SymbolFilter.Type).Select(type => type.ToDisplayString()).Order()];

    private static string Generated(SourceGeneratorTestHelper.GeneratorRunResult result)
        => string.Concat(result.GeneratedSyntaxTrees.Select(tree => tree.ToString()));

    /// <summary>What the author of the event sees: the generator's errors and the compiler's.</summary>
    private static Diagnostic[] Errors(SourceGeneratorTestHelper.GeneratorRunResult result)
        => [.. result.CompilationDiagnostics.Concat(result.OutputDiagnostics).Where(d => d.Severity == DiagnosticSeverity.Error)];

    private static void AssertBuilds(SourceGeneratorTestHelper.GeneratorRunResult result) => Assert.Empty(Errors(result));

    private void AssertOnlyError(string id, string said, string events)
    {
        var error = Assert.Single(Errors(Run(events)));

        Assert.Equal(id, error.Id);
        Assert.Contains(said, error.GetMessage());
    }

    private SourceGeneratorTestHelper.GeneratorRunResult Run(string events)
        => SourceGeneratorTestHelper.RunGenerators(
            [("Shapes.cs", Shapes), ("Events.cs", events)],
            [new ArchetypeGenerator(), new ArchetypeMixinGenerator(), new GameEventContractGenerator(), new DeriveCppNativeEventGenerator()],
            output, Common,
            assemblyName: SourceGeneratorTestHelper.SdkInternalsAssembly);
}
