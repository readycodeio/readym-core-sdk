using System.IO;
using LiteNetLib.Utils;

namespace ReadyM.Api.Multiplayer.Serialization;

/// <summary>Reading a value where a broken message is a bug and not something to handle.</summary>
public static class NetworkSerializableExtensions
{
    /// <summary>
    /// Reads the value. For bytes from the network use <see cref="INetworkSerializable.TryReadNetwork"/>, which does not throw.
    /// </summary>
    /// <exception cref="InvalidDataException">The value cannot be read. It stays as it was.</exception>
    public static void ReadNetwork<T>(this ref T value, NetDataReader reader, in NetworkSerializationContext context)
        where T : struct, INetworkSerializable
    {
        if (!value.TryReadNetwork(reader, in context))
            throw new InvalidDataException($"A {typeof(T).Name} cannot be read: the message is cut short or broken");
    }
}
