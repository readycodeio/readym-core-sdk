using LiteNetLib.Utils;

namespace ReadyM.Api.Multiplayer.Serialization;

/// <summary>A value a component, an event or an RPC carries over the network, as ISaveSerializable is one a save holds.</summary>
public interface INetworkSerializable
{
    void WriteNetwork(NetDataWriter writer, in NetworkSerializationContext context);
    void ReadNetwork(NetDataReader reader, in NetworkSerializationContext context);
}
