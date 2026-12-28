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
}
