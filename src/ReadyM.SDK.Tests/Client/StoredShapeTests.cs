using Friflo.Engine.ECS;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Tests.Client.Fixtures;

namespace ReadyM.SDK.Tests.Client;

/// <summary>What an event's members do with an entity: keep it raw beside the world it is read in, and give the shape back.</summary>
public class StoredShapeTests : ClientSdkTest
{
    [Fact]
    public void A_shape_reads_back_as_it_was_stored()
    {
        var rig = Entities.Create<Rig>();
        var world = default(EntityHandle);

        var required = EntityHandle.Store(ref world, rig);
        var optional = EntityHandle.StoreOptional<Rig>(ref world, rig);

        Assert.Equal(EntityHandle.Of(rig), EntityHandle.Of(world.Read<Rig>(required)));
        Assert.Equal(EntityHandle.Of(rig), EntityHandle.Of(Assert.NotNull(world.ReadOptional<Rig>(optional))));
    }

    [Fact]
    public void Two_shapes_read_back_from_the_one_world()
    {
        var (first, second) = (Entities.Create<Rig>(), Entities.Create<Rig>());
        var world = default(EntityHandle);

        var raw = EntityHandle.Store(ref world, first);
        EntityHandle.Store(ref world, second);

        Assert.Equal(EntityHandle.Of(first), EntityHandle.Of(world.Read<Rig>(raw)));
    }

    [Fact]
    public void A_shape_without_an_entity_leaves_the_world_alone()
    {
        var world = EntityHandle.Of(Entities.Create<Rig>());
        var before = world;

        var none = EntityHandle.Store(ref world, default(Rig));
        Assert.Equal(before, world);
        EntityHandle.StoreOptional<Rig>(ref world, null);
        EntityHandle.StoreOptional<Rig>(ref world, default(Rig));
        Assert.Equal(before, world);

        Assert.True(none == default(RawEntity));
        Assert.Equal(default, EntityHandle.Of(world.Read<Rig>(none)));
        Assert.Null(world.ReadOptional<Rig>(none));
    }

    /// <summary>Nothing is looked up, so the shape says that its entity is gone when it is used, as any other.</summary>
    [Fact]
    public void A_shape_whose_entity_is_gone_still_reads_back()
    {
        var rig = Entities.Create<Rig>();
        var world = default(EntityHandle);
        var raw = EntityHandle.StoreOptional<Rig>(ref world, rig);

        Entities.Delete(rig);

        Assert.False(Assert.NotNull(world.ReadOptional<Rig>(raw)).IsValid);
    }
}
