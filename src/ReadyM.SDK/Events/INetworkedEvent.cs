using System.ComponentModel;
using LiteNetLib.Utils;
using ReadyM.Api.Multiplayer.Protocol.Enums;
using ReadyM.Api.Multiplayer.Serialization;

namespace ReadyM.SDK.Events;

/// <summary>
/// Added to a struct marked <see cref="Attributes.NetworkedEventAttribute"/> by the source generator.
/// </summary>
/// <exclude />
[EditorBrowsable(EditorBrowsableState.Never)]
public interface INetworkedEvent
{
    [EditorBrowsable(EditorBrowsableState.Never)]
    RelayMessageCode Code { get; }

    [EditorBrowsable(EditorBrowsableState.Never)]
    void WriteNetwork(NetDataWriter writer, in NetworkSerializationContext context);
}
