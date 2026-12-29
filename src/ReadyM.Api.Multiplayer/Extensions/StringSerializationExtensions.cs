using System;
using System.ComponentModel;
using System.Text;
using LiteNetLib.Utils;

namespace ReadyM.Api.Multiplayer.Extensions;

/// <exclude />
/// <summary>Reads a string in generated code.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class StringSerializationExtensions
{
    private const char Replacement = '\uFFFD';

    /// <summary>
    /// Reads what <see cref="NetDataWriter.Put(string)"/> wrote. False when the message is too short or the bytes are not
    /// UTF-8, for which <see cref="NetDataReader.TryGetString"/> throws.
    /// </summary>
    public static bool TryReadString(this NetDataReader reader, out string value)
    {
        value = string.Empty;
        if (!reader.TryGetUShort(out var sizePlusOne))
            return false;

        // 0 is written for null and for an empty string
        if (sizePlusOne <= 1)
            return true;

        var size = sizePlusOne - 1;
        if (reader.AvailableBytes < size)
            return false;

        var start = reader.Position;
        value = Encoding.UTF8.GetString(reader.RawData, start, size);
        reader.SkipBytes(size);

        // What does not decode becomes the replacement character, which a text may also hold itself
        return value.IndexOf(Replacement) < 0
               || new ReadOnlySpan<byte>(reader.RawData, start, size).SequenceEqual(Encoding.UTF8.GetBytes(value));
    }
}
