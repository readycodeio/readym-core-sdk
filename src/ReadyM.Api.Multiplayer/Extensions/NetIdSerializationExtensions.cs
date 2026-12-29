using LiteNetLib.Utils;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.ECS.Registry;
using ReadyM.Api.Multiplayer.ECS.Values;
using ReadyM.Api.Serialization;

namespace ReadyM.Api.Multiplayer.Extensions;

internal static class NetIdSerializationExtensions
{
    public static bool TryGetNetworkId(this NetDataReader reader, out NetworkId result)
    {
        if (reader.TryGetVarUShort(out var creator) && reader.TryGetVarUInt(out var id))
        {
            result = new NetworkId(new PlayerId(creator), id);
            return true;
        }

        result = default;
        return false;
    }
    
    public static bool TryGetNetworkedComponentId(this NetDataReader reader, out NetworkedComponentId result)
    {
        if (reader.AvailableBytes >= 1)
        {
            result = reader.Get<NetworkedComponentId>();
            return true;
        }

        result = default;
        return false;
    }
}