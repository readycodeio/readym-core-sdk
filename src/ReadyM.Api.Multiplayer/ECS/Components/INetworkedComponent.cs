using System;
using Friflo.Engine.ECS;
using LiteNetLib.Utils;
using ReadyM.Api.Mapping.Tags;
using ReadyM.Api.Multiplayer.Serialization;

namespace ReadyM.Api.Multiplayer.ECS.Components;

/// <exclude />
public interface INetworkedComponent : IReadyComponent, INetworkSerializable
{
    void ClearDirty();
    void ClearDirty(int field);
    bool IsDirty { get; }
    void WriteDelta(NetDataWriter writer, in NetworkSerializationContext context);
    void ReadDelta(NetDataReader reader, in NetworkSerializationContext context);
    void ReadDeltaTracking(NetDataReader reader, in NetworkSerializationContext context, int id);
    void ReadNetworkTracking(NetDataReader reader, in NetworkSerializationContext context, int id);
    Type GetChangeComponent();
}
