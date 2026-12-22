using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using ReadyM.SDK.Archetypes.Core;
using ReadyM.SDK.Client.Systems;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Tests.Client.Fixtures;

namespace ReadyM.SDK.Tests.Client;

/// <summary>
/// Where entity handler dispatch sits in a client frame: at the moment of creation and deletion, so a system later in
/// the same update already sees what the handlers did.
/// </summary>
public class EntityDispatchFrameTests : ClientSdkTest
{
    /// <summary>Reads the spawner's entity after ModSystemUpdates in the same root update.</summary>
    private sealed class Reader(Spawner spawner, List<int> seen) : BaseSystem
    {
        protected override void OnUpdateGroup()
        {
            if (spawner.Created is { } parcel)
                seen.Add(parcel.Mark);
        }
    }

    [Fact]
    public void A_system_after_the_services_sees_the_create_handlers_write_on_an_entity_a_service_created()
    {
        var spawner = Container.Resolve<Spawner>();
        var seen = new List<int>();

        Entities.Create<World>();
        var root = new SystemRoot(Store);
        root.Add(Container.Resolve<ModSystemGate>());
        root.Add(Container.Resolve<ModSystemUpdates>());
        root.Add(new Reader(spawner, seen));

        spawner.Armed = true;
        root.Update(new UpdateTick(0.5f, 10f));

        Assert.Equal([7], seen);
    }

    [Fact]
    public void A_delete_played_back_from_a_command_buffer_runs_its_delete_handlers()
    {
        var crate = Entities.Create<Crateload>();
        var buffer = Store.GetCommandBuffer();

        buffer.DeleteEntity(EntityHandle.Of(crate).RawEntity.Id);
        buffer.Playback();

        Assert.Equal(["service", "shape"], Container.Resolve<Ledger>().Order);
    }
}
