using System.IO;
using LiteNetLib.Utils;

namespace ReadyM.Api.Serialization;

/// <summary>Writes and reads a <c>ushort</c> in the compact <see cref="VarUShort"/> encoding.</summary>
public static class VarUShortExtensions
{
    /// <summary>Writes <paramref name="value"/> in as few bytes as it needs.</summary>
    public static void PutVarUShort(this NetDataWriter writer, ushort value)
    {
        var remaining = (uint)value;
        while (remaining >= 0x80)
        {
            writer.Put((byte)(remaining | 0x80));
            remaining >>= 7;
        }

        writer.Put((byte)remaining);
    }

    /// <summary>
    /// Throws <see cref="InvalidDataException"/> for more than three bytes, more than 16 bits, or a stream that ends first.
    /// </summary>
    public static ushort GetVarUShort(this NetDataReader reader)
    {
        var value = 0u;

        for (var shift = 0; shift < 14; shift += 7)
        {
            var b = NextByte(reader);
            value |= (uint)(b & 0x7F) << shift;

            if ((b & 0x80) == 0)
                return (ushort)value;
        }

        // The third byte holds the top 2 bits and has to be the last
        var last = NextByte(reader);
        if ((last & 0x80) != 0)
            throw new InvalidDataException($"A varint takes more than {VarUShort.MaxSize} bytes");
        if (last > 0x03)
            throw new InvalidDataException($"A varint's third byte is 0x{last:X2}, which goes past 16 bits");

        return (ushort)(value | ((uint)last << 14));
    }

    /// <summary>False where <see cref="GetVarUShort"/> throws.</summary>
    public static bool TryGetVarUShort(this NetDataReader reader, out ushort value)
    {
        value = 0;
        var read = 0u;

        for (var shift = 0; shift < 14; shift += 7)
        {
            if (!reader.TryGetByte(out var b))
                return false;

            read |= (uint)(b & 0x7F) << shift;

            if ((b & 0x80) == 0)
            {
                value = (ushort)read;
                return true;
            }
        }

        // The continuation bit is past the top bits too
        if (!reader.TryGetByte(out var last) || last > 0x03)
            return false;

        value = (ushort)(read | ((uint)last << 14));
        return true;
    }

    private static byte NextByte(NetDataReader reader)
    {
        if (reader.AvailableBytes == 0)
            throw new InvalidDataException("The stream ends in the middle of a varint");

        return reader.GetByte();
    }
}
