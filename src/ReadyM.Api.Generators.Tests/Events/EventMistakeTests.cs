using Xunit;

namespace ReadyM.Api.Generators.Tests.Events;

/// <summary>A mistake in an event or a handler, which nothing would be generated for or which would mean nothing, is the one error the build gives.</summary>
public sealed class EventMistakeTests(ITestOutputHelper output)
{
    private const string Usings = """
        using ReadyM.SDK.Archetypes.Core;
        using ReadyM.SDK.Attributes;
        using ReadyM.SDK.Events;

        namespace Mod;

        """;

    private const string Rung = """
        [GameEvent(Replication.Anyone, Scope = EventScope.Server)]
        public partial struct RungEvent { public partial int Times { get; set; } }

        """;

    [Theory]
    [InlineData("[Service] public sealed partial class Ears { [EventHandler(Stage.Apply)] public void On(in int times) { } }",
        "NEVT033", "'Ears.On' is an [EventHandler] and its first parameter is not an event")]
    [InlineData("[Service] public sealed partial class Ears { [EventHandler(Stage.Apply)] public void On() { } }",
        "NEVT033", "'Ears.On' is an [EventHandler] and its first parameter is not an event")]
    [InlineData("[Service] internal sealed partial class Ears { [EventHandler(Stage.Apply)] public void On(in RungEventFields e) { } } internal struct RungEventFields;",
        "NEVT033", "'Ears.On' is an [EventHandler] and its first parameter is not an event")]
    [InlineData("public partial record Ears { [EventHandler(Stage.Apply)] public void On(in RungEvent e) { } }",
        "NEVT034", "'Ears.On' is an [EventHandler], and 'Ears' is not a plain class")]
    [InlineData("public partial struct Ears { [EventHandler(Stage.Apply)] public void On(in RungEvent e) { } }",
        "NEVT034", "'Ears.On' is an [EventHandler], and 'Ears' is not a plain class")]
    public void A_handler_nothing_would_call(string handler, string id, string error)
        => Build(Rung + handler, ModSide.Server).AssertOnlyError(id, error);

    [Theory]
    [InlineData("[GameEvent(Replication.Anyone, Scope = EventScope.Server)] public partial record struct RungEvent;",
        "NEVT035", "'RungEvent' is a record")]
    [InlineData("public static class Bells { [GameEvent(Replication.Anyone, Scope = EventScope.Server)] public partial struct RungEvent; }",
        "NEVT030", "'RungEvent' is declared inside 'Bells'")]
    public void An_event_nothing_is_generated_for(string declaration, string id, string error)
        => Build(declaration).AssertOnlyError(id, error);

    [Theory]
    [InlineData("EventScope.Server", "[Subject] public partial Player A { get; set; } [Subject] public partial Player B { get; set; }", "marks 2 members [Subject]")]
    [InlineData("EventScope.Single", "[Target] public partial Player A { get; set; } [Target] public partial Player B { get; set; }", "marks 2 members [Target]")]
    [InlineData("EventScope.Area", "[Area] public partial Area A { get; set; } [Area] public partial Area B { get; set; }", "marks 2 members [Area]")]
    [InlineData("EventScope.Cell", "[Cell] public partial Cell A { get; set; } [Cell] public partial Cell B { get; set; }", "marks 2 members [Cell]")]
    public void A_mark_on_two_members(string scope, string members, string error)
        => Build($"[GameEvent(Replication.Anyone, Scope = {scope})] public partial struct RungEvent {{ {members} }}").AssertOnlyError("NEVT005", error);

    [Theory]
    [InlineData("Subject", "Player")]
    [InlineData("Target", "Player")]
    [InlineData("Area", "Area")]
    [InlineData("Cell", "Cell")]
    public void A_mark_on_a_member_that_is_computed(string mark, string type)
        => Build($$"""
            [GameEvent(Replication.Anyone, Scope = EventScope.Server)]
            public partial struct RungEvent
            {
                public partial {{type}} Sent { get; set; }
                [{{mark}}] public {{type}} Same => Sent;
            }
            """).AssertOnlyError("NEVT037", $"'RungEvent.Same' is marked [{mark}] and is not one of the event's members");

    private GeneratedMod Build(string source, ModSide side = ModSide.Common, string name = "Mod") => GeneratedMod.Build(output, Usings + source, side, name);
}
