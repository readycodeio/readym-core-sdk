using Friflo.Engine.ECS;
using LiteNetLib.Utils;
using ReadyM.Api.ECS.Jobs;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.ECS.Registry;
using ReadyM.Api.Multiplayer.Serialization;

namespace ReadyM.Api.Multiplayer.ECS.Jobs;

internal class WriteSnapshotJob<T>(NetworkedComponentId componentId, NetworkSerializationContext context)
    : IJob<EntityStore, QueryFilter, Entity?, NetDataWriter>
    where T : struct, INetworkedComponent
{
    private readonly NetworkSerializationContext _context = context;

    public void Execute(EntityStore world, QueryFilter filter, Entity? scopeEntity, NetDataWriter writer)
    {
        var counter = 0u;

        var begin = writer.Length;
        writer.Put(componentId);

        var countPosition = writer.Length;
        writer.Put((uint)0);

        if (scopeEntity != null)
        {
            if (scopeEntity.Value.TryGetComponent<T>(out var comp))
            {
                counter++;
                writer.Put(scopeEntity.Value.GetComponent<MetadataComponent>().NetId);
                comp.WriteNetwork(writer, in _context);
            }
        }
        
        var query = world.Query<MetadataComponent, T>(filter);

        foreach (var (metaChunk, compChunk, _) in query.Chunks)
        {
            var metaSpan = metaChunk.Span;
            var compSpan = compChunk.Span;

            for (var i = 0; i < metaChunk.Length; i++)
            {
                counter++;
                writer.Put(metaSpan[i].NetId);
                compSpan[i].WriteNetwork(writer, in _context);
            }
        }

        if (counter == 0)
        {
            writer.SetPosition(begin);
            return;
        }

        var finalPosition = writer.Length;
        writer.SetPosition(countPosition);
        writer.Put(counter);

        // Reset position to the end of the data
        writer.SetPosition(finalPosition);
    }
}