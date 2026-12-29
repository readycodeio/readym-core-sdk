using System.ComponentModel;
using Friflo.Engine.ECS;
using LiteNetLib.Utils;
using Microsoft.Extensions.Logging;
using ReadyM.Api.Multiplayer.ECS.Values;
using ReadyM.Api.Multiplayer.Extensions;

namespace ReadyM.Api.Multiplayer.Serialization;

/// <summary>Writes a stored entity as its network id, and reads it back. Called by generated code.</summary>
/// <exclude />
[EditorBrowsable(EditorBrowsableState.Never)]
public static class EntityRefSerializationExtensions
{
    // GetNetworkId answers with the default for none and for a deleted entity
    public static void WriteNetwork(this RawEntity entity, NetDataWriter writer, in NetworkSerializationContext context)
        => writer.Put(context.Entities!.GetNetworkId(entity));

    // An entity that is not here is read as none, and the message goes on
    public static bool TryReadNetwork(this ref RawEntity entity, NetDataReader reader, in NetworkSerializationContext context)
    {
        if (!reader.TryGetNetworkId(out var id))
            return false;

        entity = default;
        if (id == default || context.Entities is not { } entities)
            return true;

        if (!entities.TryGetEntity(id, out entity))
            context.Logger.LogError("{Source} names entity {NetId}, which is not here, reading it as none", context.Source, id);

        return true;
    }
}
