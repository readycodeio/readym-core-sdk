using System.ComponentModel;
using LiteNetLib.Utils;
using ReadyM.Api.Multiplayer.Protocol.Enums;
using ReadyM.Api.Multiplayer.Serialization;

namespace ReadyM.SDK.Events;

/// <summary>
/// Added to a replicated <see cref="Attributes.GameEventAttribute"/> struct by the source generator.
/// </summary>
/// <exclude />
[EditorBrowsable(EditorBrowsableState.Never)]
public interface INetworkedEvent : IGameEvent
{
    [EditorBrowsable(EditorBrowsableState.Never)]
    RelayMessageCode Code { get; }

    [EditorBrowsable(EditorBrowsableState.Never)]
    void WriteNetwork(NetDataWriter writer, in NetworkSerializationContext context);
}
