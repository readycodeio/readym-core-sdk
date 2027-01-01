using Xunit;

namespace ReadyM.Api.Generators.Tests;

/// <summary>
/// Every member that holds a value is in what is generated, or the build says that it is not. One that is left out in silence reads as its
/// default on the other side, or after a load.
/// </summary>
public sealed class EveryMemberTests(ITestOutputHelper output)
{
    private const string Usings = """
        using Friflo.Engine.ECS;
        using LiteNetLib.Utils;
        using ReadyM.Api.Generators;
        using ReadyM.Api.Multiplayer.Generators;
        using ReadyM.Api.Multiplayer.Serialization;
        using ReadyM.Api.Serialization;
        using ReadyM.SDK.Attributes;

        namespace Mod;

        """;

    private const string Component = "[DeriveINetworkedComponent] public partial struct Held : IComponent";
    private const string Value = "[DeriveINetworkSerializable] public partial struct Held : INetworkSerializable";
    private const string Record = "[DeriveINetworkSerializable] public partial record struct Held : INetworkSerializable";
    private const string SavedComponent = "[DeriveSavableComponent] public partial struct Held : IComponent";
    private const string SavedValue = "[DeriveSaveSerializable] public partial struct Held";
    private const string Event = "[GameEvent(Replication.Anyone, Scope = EventScope.Server)] public partial struct Held";

    [Theory]
    [InlineData(Component, "private int _gold;", "writer.Put(_gold);")]
    [InlineData(Component, "public int Gold;", "writer.Put(Gold);")]
    [InlineData(Component, "[IncludeSerializable] internal int Gold;", "writer.Put(Gold);")]
    [InlineData(Component, "[IncludeSerializable] public int Gold { get; set; }", "writer.Put(Gold);")]
    [InlineData(Value, "private int _gold;", "writer.Put(_gold);")]
    [InlineData(Value, "public int Gold;", "writer.Put(Gold);")]
    [InlineData(Value, "[IncludeSerializable] internal int Gold;", "writer.Put(Gold);")]
    [InlineData(Value, "[IncludeSerializable] public int Gold { get; set; }", "writer.Put(Gold);")]
    [InlineData(Record, "public int Gold;", "writer.Put(Gold);")]
    [InlineData(SavedComponent, "private int _gold;", "writer.Write(_gold);")]
    [InlineData(SavedComponent, "internal int Gold;", "writer.Write(Gold);")]
    [InlineData(SavedComponent, "public int Gold;", "writer.Write(Gold);")]
    [InlineData(SavedComponent, "[ExcludeSerializable] private int _gold;", "writer.Write(_gold);")]
    [InlineData(SavedValue, "private int _gold;", "writer.Write(_gold);")]
    [InlineData(SavedValue, "internal int Gold;", "writer.Write(Gold);")]
    [InlineData(SavedValue, "public int Gold;", "writer.Write(Gold);")]
    [InlineData(Event, "public partial int Gold { get; set; }", "writer.Put(Gold);")]
    [InlineData(Event, "internal partial int Gold { get; set; }", "writer.Put(Gold);")]
    public void It_is_written(string declaration, string member, string written)
        => Assert.Contains(written, Build(declaration, member).AssertBuilds().Generated);

    [Theory]
    [InlineData(Component, "[ExcludeSerializable] private int _gold;")]
    [InlineData(Component, "[ExcludeSerializable] internal int Gold;")]
    [InlineData(Component, "[ExcludeSerializable] public int Gold { get; set; }")]
    [InlineData(Component, "public int Gold => 1;")]
    [InlineData(Component, "public static int Gold;")]
    [InlineData(Component, "public const int Gold = 1;")]
    [InlineData(Value, "[ExcludeSerializable] private int _gold;")]
    [InlineData(Value, "[ExcludeSerializable] internal int Gold;")]
    [InlineData(Value, "[ExcludeSerializable] public int Gold { get; set; }")]
    [InlineData(Value, "public int Gold => 1;")]
    [InlineData(Value, "public static int Gold;")]
    [InlineData(SavedComponent, "[SaveIgnore] private int _gold;")]
    [InlineData(SavedComponent, "[SaveIgnore] public int Gold { get; set; }")]
    [InlineData(SavedComponent, "public int Gold => 1;")]
    [InlineData(SavedComponent, "public static int Gold;")]
    [InlineData(SavedValue, "[SaveIgnore] private int _gold;")]
    [InlineData(SavedValue, "[SaveIgnore] public int Gold { get; set; }")]
    [InlineData(Event, "public int Gold => 1;")]
    public void It_may_be_left_out_when_it_says_so_or_holds_nothing(string declaration, string member)
    {
        var written = Build(declaration, member).AssertBuilds().Generated;

        Assert.DoesNotContain("Put(Gold)", written);
        Assert.DoesNotContain("Put(_gold)", written);
        Assert.DoesNotContain("\"Gold\"", written);
    }

    [Theory]
    [InlineData(Component, "internal int Gold;", "Held.Gold is an internal field, so it would not be sent. Make it private or public, or mark it [ExcludeSerializable]")]
    [InlineData(Component, "public int Gold { get; set; }", "Held.Gold is a property, so it would not be sent. Keep its value in a field, or mark it [ExcludeSerializable]")]
    [InlineData(Component, "[IncludeSerializable, ExcludeSerializable] private int _gold;", "Cannot have `IncludeSerializable` and `ExcludeSerializable` on the same field: _gold")]
    [InlineData(Value, "internal int Gold;", "Held.Gold is an internal field, so it would not be sent")]
    [InlineData(Value, "public int Gold { get; set; }", "Held.Gold is a property, so it would not be sent")]
    [InlineData(Value, "[IncludeSerializable, ExcludeSerializable] private int _gold;", "Cannot have `IncludeSerializable` and `ExcludeSerializable` on the same field: _gold")]
    [InlineData(SavedComponent, "public int Gold { get; set; }", "Held.Gold is a property, so it would not be saved. Keep its value in a field, or mark it [SaveIgnore]")]
    [InlineData(SavedValue, "public int Gold { get; set; }", "Held.Gold is a property, so it would not be saved")]
    [InlineData(SavedComponent, "private int _gold; public int Gold;", "Held: _gold and Gold would be saved under one name, \"Gold\"")]
    [InlineData(SavedValue, "private int _gold; public int Gold;", "Held: _gold and Gold would be saved under one name, \"Gold\"")]
    public void It_is_an_error_when_it_would_be_left_out(string declaration, string member, string error)
        => Build(declaration, member).AssertOnlyError("CS1029", error);

    [Theory]
    [InlineData("public int Gold { get; set; }", "NEVT017", "'Held.Gold' is not partial")]
    [InlineData("public int Gold;", "NEVT015", "'Held.Gold' is a field")]
    public void An_event_says_so_with_its_own_error(string member, string id, string error)
        => Build(Event, member).AssertOnlyError(id, error);

    /// <summary>A mode other than the default one says itself what it leaves out.</summary>
    [Fact]
    public void A_mode_that_is_stated_leaves_out_what_it_does_not_name()
        => Assert.DoesNotContain("Put(Gold)", Build(
            "[DeriveINetworkSerializable(SerializableMode.MapFields | SerializableMode.MapPrivate)] public partial struct Held : INetworkSerializable",
            "public int Gold;").AssertBuilds().Generated);

    /// <summary>However the attribute is written, it is the same attribute.</summary>
    [Theory]
    [InlineData("ReadyM.Api.Multiplayer.Generators.DeriveINetworkedComponent", "_dirtyMask")]
    [InlineData("DeriveINetworkedComponentAttribute", "_dirtyMask")]
    [InlineData("global::ReadyM.Api.Multiplayer.Generators.DeriveINetworkSerializableAttribute", "writer.Put(_gold);")]
    [InlineData("DeriveINetworkSerializableAttribute", "writer.Put(_gold);")]
    [InlineData("ReadyM.Api.Generators.DeriveSavableComponent", "writer.Write(_gold);")]
    [InlineData("ReadyM.Api.Generators.DeriveSaveSerializable", "writer.Write(_gold);")]
    public void The_attribute_may_be_written_in_full(string attribute, string generated)
        => Assert.Contains(generated, Build($"[{attribute}] public partial struct Held : IComponent", "private int _gold;").AssertBuilds().Generated);

    private GeneratedMod Build(string declaration, string member)
        => GeneratedMod.Build(output, $$"""
            {{Usings}}{{declaration}}
            {
                {{member}}
            }
            """, name: GeneratedMod.SdkInternals);
}
