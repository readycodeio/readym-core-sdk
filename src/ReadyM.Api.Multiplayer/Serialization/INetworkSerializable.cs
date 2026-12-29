using LiteNetLib.Utils;

namespace ReadyM.Api.Multiplayer.Serialization;

/// <summary>A value a component, an event or an RPC carries over the network, as ISaveSerializable is one a save holds.</summary>
public interface INetworkSerializable
{
    void WriteNetwork(NetDataWriter writer, in NetworkSerializationContext context);

    /// <summary>
    /// Reads the value. False when the message is broken, for example too short: the value then stays as it was, and nothing
    /// that follows it in the message can be read.
    /// </summary>
    bool TryReadNetwork(NetDataReader reader, in NetworkSerializationContext context);
}
