using LiteNetLib;
using LiteNetLib.Utils;

namespace ReadyM.Api.Multiplayer.Extensions;

/// <exclude />
/// <summary>Public because generated RPC code uses it, not intended for direct use by mod developers.</summary>
public static class NetDataReaderExtensions
{
    /// <summary>
    /// Gives a received message back to LiteNetLib, which uses its buffer for another one. Called once, by whoever owns the
    /// reader, on any thread, and the reader is not used afterwards. Does nothing for a reader that is not a received message.
    /// </summary>
    public static void Release(this NetDataReader reader)
    {
        if (reader is NetPacketReader message)
            message.Recycle();
    }

    /// <summary>
    /// Reads how many items follow. False when the count is negative or larger than the bytes left, since an item takes at least
    /// one: whoever reads them can then allocate for that many.
    /// </summary>
    public static bool TryGetCount(this NetDataReader reader, out int count)
    {
        if (reader.TryGetInt(out count) && count >= 0 && count <= reader.AvailableBytes)
            return true;

        count = 0;
        return false;
    }

    /// <summary>The same for a count that is a uint on the wire.</summary>
    internal static bool TryGetUIntCount(this NetDataReader reader, out int count)
    {
        if (reader.TryGetUInt(out var sent) && sent <= reader.AvailableBytes)
        {
            count = (int)sent;
            return true;
        }

        count = 0;
        return false;
    }
}
