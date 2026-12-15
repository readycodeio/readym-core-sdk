using ReadyM.Api.Multiplayer.ECS.Values;
using ReadyM.Api.Saves;

namespace ReadyM.Api.Multiplayer.Saves;

internal interface INetworkEntitySaveWriteContext : ISaveWriteContext
{
    void WriteEntityRef(ISaveWriter writer, NetworkId netId);
}
