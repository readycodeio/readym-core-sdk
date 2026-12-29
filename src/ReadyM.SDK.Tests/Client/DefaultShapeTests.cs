using ReadyM.SDK.Entities;
using ReadyM.SDK.Exceptions;
using ReadyM.SDK.Tests.Client.Fixtures;

namespace ReadyM.SDK.Tests.Client;

/// <summary>A shape with no entity behind it, which an RPC argument may be, says so instead of failing on a null.</summary>
public class DefaultShapeTests : ClientSdkTest
{
    [Fact]
    public void It_is_not_valid()
    {
        Assert.False(default(Rig).IsValid);
        Assert.False(EntityHandle.Of(default(Rig)).IsAlive());
        Assert.False(default(Rig).Is<Telemetry>());
        Assert.False(default(Rig).TryAs(out Telemetry _));
    }

    [Fact]
    public void Reading_or_writing_a_value_says_that_there_is_no_entity()
    {
        var rig = default(Rig);

        AssertNoEntity(() => _ = rig.Serial);
        AssertNoEntity(() => _ = rig.Ticks);
        AssertNoEntity(() => rig.Serial = 1);
        AssertNoEntity(() => _ = rig.GetMembers(0));
        AssertNoEntity(() => rig.AddMembers(1));
        AssertNoEntity(() => rig.As<Telemetry>(), "Cannot cast");
    }

    private static void AssertNoEntity(Action use, string message = "There is no entity here")
        => Assert.Contains(message, Assert.Throws<InvalidEntityException>(use).Message);
}
