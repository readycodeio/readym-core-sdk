using LiteNetLib.Utils;
using ReadyM.Api.Multiplayer.Serialization;
using ReadyM.Api.Serialization;
using ReadyM.Native.Container;
using ReadyM.Native.Serialization;

namespace ReadyM.Api.Multiplayer.Interning;

/// <summary>Writes and reads a string marked [Interned]. Called by generated code.</summary>
public static class InternedStringCodec
{
    // One varint: 0 when the string follows, and the id plus one otherwise
    private const uint InlineString = 0;

    public static void Write(NetDataWriter writer, in NativeString256 value, in NetworkSerializationContext context)
    {
        if (context.InternedStrings.TryGetIdForWrite(value, out var id))
        {
            writer.PutVarUInt(id + 1);
            return;
        }

        writer.PutVarUInt(InlineString);
        value.Serialize(writer);
    }

    public static void Read(NetDataReader reader, ref NativeString256 value, in NetworkSerializationContext context)
    {
        var encoded = reader.GetVarUInt();
        if (encoded == InlineString)
        {
            value.Deserialize(reader);
            return;
        }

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
    }
}
