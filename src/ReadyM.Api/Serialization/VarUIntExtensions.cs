using System.IO;
using LiteNetLib.Utils;

namespace ReadyM.Api.Serialization;

/// <summary>Writes and reads a <c>uint</c> in the compact <see cref="VarUInt"/> encoding.</summary>
public static class VarUIntExtensions
{
    /// <summary>Writes <paramref name="value"/> in as few bytes as it needs.</summary>
    public static void PutVarUInt(this NetDataWriter writer, uint value)
    {
        while (value >= 0x80)
        {
            writer.Put((byte)(value | 0x80));
            value >>= 7;
        }

        writer.Put((byte)value);
    }

    /// <summary>
    /// Throws <see cref="InvalidDataException"/> for more than five bytes, more than 32 bits, or a stream that ends first.
    /// </summary>
    public static uint GetVarUInt(this NetDataReader reader)
    {
        var value = 0u;

        for (var shift = 0; shift < 28; shift += 7)
        {
            var b = NextByte(reader);
            value |= (uint)(b & 0x7F) << shift;

            if ((b & 0x80) == 0)
                return value;
        }

        // The fifth byte holds the top 4 bits and has to be the last
        var last = NextByte(reader);
        if ((last & 0x80) != 0)
            throw new InvalidDataException($"A varint takes more than {VarUInt.MaxSize} bytes");
        if (last > 0x0F)
            throw new InvalidDataException($"A varint's fifth byte is 0x{last:X2}, which goes past 32 bits");

        return value | ((uint)last << 28);
    }

    /// <summary>False where <see cref="GetVarUInt"/> throws.</summary>
    public static bool TryGetVarUInt(this NetDataReader reader, out uint value)
    {
        value = 0;
        var read = 0u;

        for (var shift = 0; shift < 28; shift += 7)
        {
            if (!reader.TryGetByte(out var b))
                return false;

            read |= (uint)(b & 0x7F) << shift;

            if ((b & 0x80) == 0)
            {
                value = read;
                return true;
            }
        }

        // The continuation bit is past the top bits too
        if (!reader.TryGetByte(out var last) || last > 0x0F)
            return false;

        value = read | ((uint)last << 28);
        return true;
    }

    private static byte NextByte(NetDataReader reader)
    {
        if (reader.AvailableBytes == 0)
            throw new InvalidDataException("The stream ends in the middle of a varint");

        return reader.GetByte();
    }
}
