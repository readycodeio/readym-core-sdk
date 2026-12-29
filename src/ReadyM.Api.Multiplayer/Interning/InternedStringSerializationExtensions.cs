using LiteNetLib.Utils;
using ReadyM.Api.Multiplayer.Serialization;
using ReadyM.Api.Serialization;
using ReadyM.Native.Container;
using ReadyM.Native.Serialization;

namespace ReadyM.Api.Multiplayer.Interning;

/// <summary>Writes and reads a string marked [Interned]. Called by generated code.</summary>
public static class InternedStringSerializationExtensions
{
    // One varint: 0 when the string follows, and the id plus one otherwise
    private const uint InlineString = 0;

    public static void SerializeInterned(this in NativeString256 value, NetDataWriter writer, in NetworkSerializationContext context)
    {
        if (context.InternedStrings.TryGetIdForWrite(value, out var id))
        {
            writer.PutVarUInt(id + 1);
            return;
        }

        writer.PutVarUInt(InlineString);
        value.Serialize(writer);
    }

    public static bool TryDeserializeInterned(this ref NativeString256 value, NetDataReader reader, in NetworkSerializationContext context)
    {
        if (!reader.TryGetVarUInt(out var encoded))
            return false;

        if (encoded == InlineString)
            return value.TryDeserialize(reader);

        var id = encoded - 1;

        // An id the reader cannot resolve has already been read past, so the rest of the message reads correctly
        if (context.InternedStrings.TryResolve(id, out var name))
        {
            value = name;
        }
        else
        {
            value = default;
            context.InternedStrings.ReportUnresolved(id);
        }

        return true;
    }
}
