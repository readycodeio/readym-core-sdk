using Xunit;

namespace ReadyM.Api.Generators.Tests.Events;

/// <summary>The handler sets generated for a mod, run a stage at a time as the SDK's coordinator does.</summary>
public sealed class EventHandlerRunTests(ITestOutputHelper output)
{
    private const string Common = """
        using ReadyM.SDK.Attributes;
        namespace Common;
        public enum Why { Loud, Late }
        [GameEvent(Replication.Anyone, Scope = EventScope.Server, Reject = typeof(Why))]
        public partial struct RungEvent { public partial int Times { get; set; } }
        [GameEvent(Replication.Anyone, Scope = EventScope.Server, Reject = typeof(Why))]
        public partial struct TornEvent { public partial int Times { get; set; } }
        [GameEvent(Replication.None)]
        public partial struct LocalEvent { public partial int Times { get; set; } }
        """;

    private const string Usings = """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using Common;
        using Friflo.Engine.ECS;
        using Microsoft.Extensions.Logging;
        using ReadyM.Api.Idents;
        using ReadyM.Api.Multiplayer.RPC;
        using ReadyM.SDK.Attributes;
        using ReadyM.SDK.Events;

        namespace Mod;

        """;

    /// <summary>Runs a stage, and says which handlers ran, what was logged and how the event was left.</summary>
    private const string Runner = """
        internal static class Runner
        {
            public static readonly List<string> Said = new();
            public static string Throws = "";

            public static void Ran(string handler)
            {
                Said.Add("  " + handler);
                if (Throws == handler)
                    throw new InvalidOperationException("broken");
            }

            public static EventCancellation Stage<T>(IGameEventHandlers<T> handlers, Stage stage, ref T raised, string throws = "", EventCancellation? cancellation = null, bool raising = false)
                where T : struct, IGameEvent
            {
                cancellation ??= new EventCancellation();
                Throws = throws;
                Said.Add($"{typeof(T).Name} {stage}{(throws == "" ? "" : $", {throws} throws")}");
                handlers.Run(stage, ref raised, new EventContext(new PlayerId(7), raising, cancellation, DimensionId.Main));
                if (cancellation.IsCancelled)
                    Said.Add($"  cancelled: {cancellation.Reason ?? "no reason"}");
                return cancellation;
            }
        }

        internal sealed class Registry : INetworkedEventRegistry
        {
            public void Declare<T>(INetworkedEventContract<T> contract) where T : struct, INetworkedEvent { }
            public void DeclareLocal<T>() where T : struct, IGameEvent { }
            public void AddHandlers<THandlers, T>(RpcSide side) where THandlers : class, IGameEventHandlers<T> where T : struct, IGameEvent
                => Runner.Said.Add($"{typeof(THandlers).Name} for {typeof(T).Name} on {side}");
        }
        """;

    [Fact]
    public void Local_rejections_need_no_wire_reason()
    {
        var said = Run(ModSide.Server, """
            [Service] public sealed partial class Bell
            {
                [EventHandler(Stage.Rejected)] public void Quiet(in LocalEvent e) => Runner.Ran("Quiet");
                [EventHandler(Stage.Rejected)] public void Tell(in LocalEvent e, EventContext context) => Runner.Ran($"By {context.CancelledBy}");
            }
            """, """
                var bell = new ReadyM.SDK.Tests.Generated.LocalEventHandlers(new Bell(), log);
                var raised = new LocalEvent();
                Runner.Stage(bell, Stage.Rejected, ref raised, cancellation: EventCancellation.Cancelled("rules", null));
            """);

        Assert.Equal(["LocalEventHandlers for LocalEvent on Server", "LocalEvent Rejected", "  Quiet", "  By rules", "  cancelled: no reason"], said);
    }

    [Fact]
    public void Every_handler_of_a_server_mod_runs_in_its_stage()
    {
        var said = Run(ModSide.Server, """
            [Service] public sealed partial class First
            {
                [EventHandler(Stage.Validate)] public void CheckOne(in RungEvent e, EventContext context) { Runner.Ran("CheckOne"); if (e.Times == 100) context.Cancel(Why.Loud); }
                [EventHandler(Stage.Validate)] public void CheckTwo(in RungEvent e) => Runner.Ran("CheckTwo");
                [EventHandler(Stage.Filter)] public void Double(ref RungEvent e) { Runner.Ran("Double"); e.Times *= 2; }
                [EventHandler(Stage.Filter)] public void Add(ref RungEvent e, EventContext context) { Runner.Ran("Add"); e.Times += 1; }
                [EventHandler(Stage.Apply)] public void ApplyOne(in RungEvent e) => Runner.Ran("ApplyOne");
                [EventHandler(Stage.Observe)] public void ObserveOne(in RungEvent e) => Runner.Ran("ObserveOne");
                [EventHandler(Stage.Rejected)] public void Refused(in RungEvent e, Why why) => Runner.Ran($"Refused {why}");
            }

            public sealed partial class First
            {
                [EventHandler(Stage.Apply)] public void ApplyTwo(in RungEvent e) => Runner.Ran("ApplyTwo");
            }

            [Service] public sealed partial class Second
            {
                [EventHandler(Stage.Apply, After = "other.mod")] public void ApplyThree(in RungEvent e, EventContext context) => Runner.Ran($"ApplyThree from {context.Origin.RawValue}");
                [EventHandler(Stage.Observe)] public void ObserveTwo(in RungEvent e) => Runner.Ran("ObserveTwo");
                [EventHandler(Stage.Apply)] public void Torn(in TornEvent e) => Runner.Ran("Torn");
            }
            """, """
                var rung = new ReadyM.SDK.Tests.Generated.RungEventHandlers(new First(), new Second(), log);
                var torn = new ReadyM.SDK.Tests.Generated.TornEventHandlers(new Second(), log);
                Runner.Said.Add($"{rung.Mod} after {string.Join(",", rung.After)}");

                var raised = new RungEvent { Times = 5 };
                Runner.Stage(rung, Stage.Validate, ref raised);
                Runner.Stage(rung, Stage.Filter, ref raised);
                Runner.Said.Add($"  times {raised.Times}");
                Runner.Stage(rung, Stage.Apply, ref raised);
                Runner.Stage(rung, Stage.Observe, ref raised);
                var other = new TornEvent();
                Runner.Stage(torn, Stage.Apply, ref other);

                // A refusal stops the rest of its stage, and is told to who asked for a reason only when there is one
                var loud = new RungEvent { Times = 100 };
                var refused = Runner.Stage(rung, Stage.Validate, ref loud);
                Runner.Stage(rung, Stage.Rejected, ref loud, cancellation: refused);
                Runner.Stage(rung, Stage.Rejected, ref loud, cancellation: EventCancellation.Cancelled("mod", null));

                // A handler that decides and throws refuses, any other is skipped
                Runner.Stage(rung, Stage.Validate, ref raised, throws: "CheckOne");
                Runner.Stage(rung, Stage.Filter, ref raised, throws: "Double");
                Runner.Stage(rung, Stage.Apply, ref raised, throws: "ApplyOne");
                Runner.Stage(rung, Stage.Observe, ref raised, throws: "ObserveOne");
            """);

        Assert.Equal(
        [
            "RungEventHandlers for RungEvent on Server",
            "TornEventHandlers for TornEvent on Server",
            "ReadyM.SDK.Tests after other.mod",
            "RungEvent Validate", "  CheckOne", "  CheckTwo",
            "RungEvent Filter", "  Double", "  Add", "  times 11",
            "RungEvent Apply", "  ApplyOne", "  ApplyTwo", "  ApplyThree from 7",
            "RungEvent Observe", "  ObserveOne", "  ObserveTwo",
            "TornEvent Apply", "  Torn",
            "RungEvent Validate", "  CheckOne", "  cancelled: Loud",
            "RungEvent Rejected", "  Refused Loud", "  cancelled: Loud",
            "RungEvent Rejected", "  cancelled: no reason",
            "RungEvent Validate, CheckOne throws", "  CheckOne", Thrown("First.CheckOne", "Validate", "the event is refused"), "  cancelled: no reason",
            "RungEvent Filter, Double throws", "  Double", Thrown("First.Double", "Filter", "the event is refused"), "  cancelled: no reason",
            "RungEvent Apply, ApplyOne throws", "  ApplyOne", Thrown("First.ApplyOne", "Apply", "it is skipped for this event"), "  ApplyTwo", "  ApplyThree from 7",
            "RungEvent Observe, ObserveOne throws", "  ObserveOne", Thrown("First.ObserveOne", "Observe", "it is skipped for this event"), "  ObserveTwo",
        ], said);
    }

    [Fact]
    public void Every_handler_of_a_client_mod_runs_in_its_stage()
    {
        var said = Run(ModSide.Client, """
            [Service] public sealed partial class View
            {
                [EventHandler(Stage.Apply, SkipOnRaisingClient = true)] public void Play(in RungEvent e) => Runner.Ran("Play");
                [EventHandler(Stage.Apply)] public void Show(in RungEvent e) => Runner.Ran("Show");
                [EventHandler(Stage.Rejected)] public void Tell(in RungEvent e, Why why, EventContext context) => Runner.Ran($"Tell {why} by {context.CancelledBy}");
                [EventHandler(Stage.Observe)] public void Torn(in TornEvent e) => Runner.Ran("Torn");
            }
            """, """
                var rung = new ReadyM.SDK.Tests.Generated.RungEventHandlers(new View(), log);
                var torn = new ReadyM.SDK.Tests.Generated.TornEventHandlers(new View(), log);
                var raised = new RungEvent();
                var other = new TornEvent();
                Runner.Stage(rung, Stage.Apply, ref raised);
                Runner.Stage(rung, Stage.Apply, ref raised, raising: true);
                Runner.Stage(rung, Stage.Rejected, ref raised, cancellation: EventCancellation.Cancelled("bell.mod", Why.Late));
                Runner.Stage(torn, Stage.Observe, ref other);
            """);

        Assert.Equal(
        [
            "RungEventHandlers for RungEvent on Client",
            "TornEventHandlers for TornEvent on Client",
            "RungEvent Apply", "  Play", "  Show",
            "RungEvent Apply", "  Show",
            "RungEvent Rejected", "  Tell Late by bell.mod", "  cancelled: Late",
            "TornEvent Observe", "  Torn",
        ], said);
    }

    private static string Thrown(string handler, string stage, string then)
        => $"Error: Event handler {handler} of mod 'ReadyM.SDK.Tests' threw at Stage.{stage} of RungEvent from PlayerId[7], {then}";

    private string[] Run(ModSide side, string handlers, string test)
        => GeneratedMod.Build(output,
        [
            ("Handlers.cs", Usings + handlers),
            ("Runner.cs", Usings + Runner),
            ("World.cs", FakeWorld.Source),
            ("Test.cs", $$"""
                {{Usings}}public static class Test
                {
                    public static string[] Run()
                    {
                        var log = new Said(Runner.Said);
                        ReadyM.SDK.Generated.NetworkedEventHandlerDeclarations.DeclareAll(new Registry());
                        {{test}}
                        return Runner.Said.ToArray();
                    }
                }
                """)
        ], side, GeneratedMod.SdkInternals, GeneratedMod.Build(output, Common, name: "Common")).RunTest();
}
