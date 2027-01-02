using Xunit;

namespace ReadyM.Api.Generators.Tests;

/// <summary>Two types of one name in two namespaces, and one type written in two parts, each of which used to stop a generator.</summary>
public sealed class OneNameTwiceTests(ITestOutputHelper output)
{
    private const string Usings = """
        using Friflo.Engine.ECS;
        using ReadyM.Api.Attributes;
        using ReadyM.Api.Generators;
        using ReadyM.Api.Multiplayer.Generators;
        using ReadyM.Api.Multiplayer.Serialization;
        using ReadyM.Api.Serialization;
        using ReadyM.SDK.Attributes;
        using ReadyM.SDK.Events;

        """;

    [Theory]
    [InlineData("[DeriveINetworkedComponent] public partial struct Held : IComponent { private int _a; }")]
    [InlineData("[DeriveINetworkSerializable] public partial struct Held : INetworkSerializable { private int _a; }")]
    [InlineData("[DeriveSavableComponent] public partial struct Held : IComponent { private int _a; }")]
    [InlineData("[DeriveSaveSerializable] public partial struct Held { private int _a; }")]
    [InlineData("[DeriveJsonSerializable] public partial struct Held { public Held(int a) => _a = a; private int _a; }")]
    [InlineData("[DeriveNativeBinding] public partial struct Held { private nint _a; }")]
    [InlineData("[Archetype(Replication = Replication.Anyone)] public readonly partial struct Held { public partial int A { get; set; } }")]
    [InlineData("[ArchetypeMixin(Replication.Anyone)] public readonly partial struct Held { public partial int A { get; set; } }")]
    [InlineData("[GameEvent(Replication.None)] public partial struct HeldEvent { public partial int A { get; set; } }")]
    [InlineData("[Service] public sealed partial class Held { private void Update() { } }")]
    public void Two_of_one_name_are_both_generated(string declaration)
    {
        var both = Build($"namespace Mod.One {{ {declaration} }} namespace Mod.Two {{ {declaration} }}").AssertBuilds().Generated;

        Assert.Contains("namespace Mod.One;", both);
        Assert.Contains("namespace Mod.Two;", both);
    }

    [Fact]
    public void Two_events_of_one_name_are_an_error_at_each()
    {
        const string rung = "[GameEvent(Replication.Anyone, Scope = EventScope.Server)] public partial struct RungEvent { public partial int Times { get; set; } }";

        Build($"namespace Mod.One {{ {rung} }} namespace Mod.Two {{ {rung} }}").AssertOnlyErrors("NEVT036",
            "'Mod.One.RungEvent' and 'Mod.Two.RungEvent' have the same name", "'Mod.Two.RungEvent' and 'Mod.One.RungEvent' have the same name");
    }

    /// <summary>Events of a mod are in whatever namespaces it likes, and all of them find their codes.</summary>
    [Fact]
    public void Events_in_two_namespaces_are_both_generated()
        => Build("""
            namespace Mod.One { [GameEvent(Replication.Anyone, Scope = EventScope.Server)] public partial struct RungEvent { public partial int Times { get; set; } } }
            namespace Mod.Two { [GameEvent(Replication.Anyone, Scope = EventScope.Server)] public partial struct TornEvent { public partial int Times { get; set; } } }
            """).AssertBuilds();

    [Theory]
    [InlineData("[DeriveINetworkedComponent] public partial struct Held : IComponent { private int _a; }", "public partial struct Held { public int Twice => _a * 2; }")]
    [InlineData("[DeriveINetworkSerializable] public partial struct Held { private int _a; }", "[System.Serializable] public partial struct Held { public int Twice => _a * 2; }")]
    [InlineData("[DeriveSavableComponent] public partial struct Held : IComponent { private int _a; }", "[System.Serializable] public partial struct Held { public int Twice => _a * 2; }")]
    [InlineData("[GameEvent(Replication.Anyone, Scope = EventScope.Server)] public partial struct HeldEvent { public partial int A { get; set; } }", "[System.Serializable] public partial struct HeldEvent { public int Twice => A * 2; }")]
    [InlineData("[RpcContracts] public static partial class K { [ClientToServer] public static partial void Ping(int a); }", "[System.Obsolete] public static partial class K { [ServerToClient] public static partial void Pong(int a); }")]
    [InlineData("[Archetype(Replication = Replication.Anyone)] public readonly partial struct Held { public partial int A { get; set; } }", "[System.Serializable] public readonly partial struct Held { public int Twice => A * 2; }")]
    [InlineData("[Service] public sealed partial class Held { private void Update() { } }", "[System.Serializable] public sealed partial class Held { private void Start() { } }")]
    public void A_type_in_two_parts_is_generated_once(string one, string other) => Build($"namespace Mod; {one} {other}").AssertBuilds();

    [Theory]
    [InlineData(ModSide.Server)]
    [InlineData(ModSide.Client)]
    public void An_rpc_class_in_two_parts_is_generated_once(ModSide side)
    {
        var common = GeneratedMod.Build(output, """
            using ReadyM.SDK.Attributes;
            namespace Common;
            [RpcContracts] public static partial class K { [ClientToServer] public static partial void Ping(int a); [ServerToClient] public static partial void Pong(int a); }
            """, name: "Common");

        GeneratedMod.Build(output, """
            using ReadyM.SDK.Attributes;
            namespace Mod;
            [RpcHandlersFor(typeof(Common.K))] public partial class Hands { }
            public partial class Hands { public int Count; }
            """, side, references: common).AssertBuilds();
    }

    [Fact]
    public void A_service_named_GameEvent_can_handle_an_event()
        => GeneratedMod.Build(output, """
            using ReadyM.SDK.Attributes;
            namespace Mod;
            [GameEventAttribute(Replication.None)]
            public partial struct HitEvent { public partial int Damage { get; set; } }
            [Service]
            public sealed partial class GameEvent
            {
                [EventHandler(Stage.Apply)]
                public void OnHit(in HitEvent e) { }
            }
            """, ModSide.Server).AssertBuilds();

    /// <summary>Each handler class of a name is told from the other, and each event from another assembly's of its name.</summary>
    [Fact]
    public void Handler_classes_and_events_of_one_name_are_kept_apart()
    {
        GeneratedMod Common(string name) => GeneratedMod.Build(output, $$"""
            using ReadyM.SDK.Attributes;
            namespace {{name}};
            [GameEvent(Replication.Anyone, Scope = EventScope.Server)] public partial struct RungEvent { public partial int Times { get; set; } }
            """, name: name);

        var handlers = GeneratedMod.Build(output, """
            using ReadyM.SDK.Attributes;
            namespace Mod.One { [Service] public sealed partial class Ears { [EventHandler(Stage.Apply)] public void On(in Bells.RungEvent e) { } } }
            namespace Mod.Two { [Service] public sealed partial class Ears { [EventHandler(Stage.Apply)] public void On(in Bells.RungEvent e) { } } }
            namespace Mod.Two { [Service] public sealed partial class Nose { [EventHandler(Stage.Apply)] public void On(in Phones.RungEvent e) { } } }
            """, ModSide.Server, references: [Common("Bells"), Common("Phones")]).AssertBuilds().Generated;

        Assert.Contains("handler0Ears.On(in gameEvent);", handlers);
        Assert.Contains("handler1Ears.On(in gameEvent);", handlers);
        Assert.Contains("handler0Nose.On(in gameEvent);", handlers);
    }

    private GeneratedMod Build(string source) => GeneratedMod.Build(output, Usings + source, name: GeneratedMod.SdkInternals);
}
