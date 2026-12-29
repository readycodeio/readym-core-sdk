
using LiteNetLib.Utils;
using ReadyM.Api.Multiplayer.Serialization;
using ReadyM.SDK.Entities;
using ReadyM.SDK.TestHarness;
using ReadyM.SDK.Tests.Client.Fixtures;

namespace ReadyM.SDK.Tests.Client;

/// <summary>
/// A replicated shape written on one side and read on another. The generated component is what
/// crosses, so this is the whole of what replicating buys once the wire is out of the picture.
/// </summary>
public class ReplicationRoundTripTests : ClientSdkTest
{
    private static readonly NetworkSerializationContext Context = new(
        new StubInternedStrings(), new FakeNetworkedEntities(), new FailOnErrorLogger(), nameof(ReplicationRoundTripTests));

    private static byte[] Snapshot<T>(in T component) where T : struct, global::ReadyM.Api.Multiplayer.ECS.Components.INetworkedComponent
    {
        var writer = new NetDataWriter();

        component.WriteNetwork(writer, in Context);

        return writer.CopyData();
    }

    private static byte[] Delta<T>(in T component) where T : struct, global::ReadyM.Api.Multiplayer.ECS.Components.INetworkedComponent
    {
        var writer = new NetDataWriter();

        component.WriteDelta(writer, in Context);

        return writer.CopyData();
    }

    [Fact]
    public void A_snapshot_carries_every_value_across()
    {
        var rig = Entities.Create<Rig>();

        rig.Ticks = 11;
        rig.Load = 2.5f;

        var sent = Snapshot(EntityHandle.Of(rig).GetComponent<TelemetryComponent>());

        var received = default(TelemetryComponent);
        received.ReadNetwork(new NetDataReader(sent), in Context);

        Assert.Equal(11, received.Ticks);
        Assert.Equal(2.5f, received.Load);
    }

    /// <summary>A delta carries only what changed, which is what the dirty mask is for.</summary>
    [Fact]
    public void A_delta_carries_only_what_changed()
    {
        var rig = Entities.Create<Rig>();

        rig.Ticks = 1;
        rig.Load = 1f;

        var received = default(TelemetryComponent);
        received.ReadNetwork(new NetDataReader(Snapshot(EntityHandle.Of(rig).GetComponent<TelemetryComponent>())), in Context);

        // Moved apart from the sender, so a delta that carried everything would overwrite it and
        // a delta that carried only the change would leave it alone.
        received.Load = 99f;

        EntityHandle.Of(rig).GetComponent<TelemetryComponent>().ClearDirty();

        rig.Ticks = 7;

        Assert.True(received.TryReadDelta(new NetDataReader(Delta(EntityHandle.Of(rig).GetComponent<TelemetryComponent>())), in Context));

        Assert.Equal(7, received.Ticks);
        Assert.Equal(99f, received.Load);
    }

    /// <summary>Sending is what clears the mark, so the next delta carries the next change and nothing else.</summary>
    [Fact]
    public void Clearing_after_a_send_leaves_nothing_to_send()
    {
        var rig = Entities.Create<Rig>();

        rig.Ticks = 4;

        Assert.True(EntityHandle.Of(rig).GetComponent<TelemetryComponent>().IsDirty);

        EntityHandle.Of(rig).GetComponent<TelemetryComponent>().ClearDirty();

        Assert.False(EntityHandle.Of(rig).GetComponent<TelemetryComponent>().IsDirty);
    }

    /// <summary>
    /// The collection travels by value, so the far side holds its own copy rather than a view of
    /// memory it does not own.
    /// </summary>
    [Fact]
    public void Reading_a_broken_message_throws_and_leaves_the_component_as_it_was()
    {
        var component = new TelemetryComponent();
        var before = Snapshot(component);

        var error = Assert.Throws<InvalidDataException>(() => component.ReadNetwork(new NetDataReader(before[..^1]), in Context));

        Assert.Contains(nameof(TelemetryComponent), error.Message);
        Assert.Equal(before, Snapshot(component));
    }

    [Fact]
    public void A_native_collection_crosses_intact()
    {
        var rig = Entities.Create<Rig>();

        rig.AddMembers(3);
        rig.AddMembers(8);

        var sent = Snapshot(EntityHandle.Of(rig).GetComponent<RosterComponent>());

        var received = default(RosterComponent);
        received.ReadNetwork(new NetDataReader(sent), in Context);

        Assert.Equal(2, received.MembersCount);
        Assert.Equal(3, received.GetMembers(0));
        Assert.Equal(8, received.GetMembers(1));
    }
}
