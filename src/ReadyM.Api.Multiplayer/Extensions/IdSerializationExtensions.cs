using LiteNetLib.Utils;
using ReadyM.Api.Multiplayer.Serialization;

namespace ReadyM.Api.Multiplayer.Extensions;

/// <exclude />
/// <summary>
/// Lets generated code write an id the way it writes every other value.
/// </summary>
public static class IdSerializationExtensions
{
    public static void WriteNetwork<T>(this T value, NetDataWriter writer, in NetworkSerializationContext context)
        where T : struct, INetSerializable
        => value.Serialize(writer);

    public static void ReadNetwork<T>(this ref T value, NetDataReader reader, in NetworkSerializationContext context)
        where T : struct, INetSerializable
        => value.Deserialize(reader);
}
