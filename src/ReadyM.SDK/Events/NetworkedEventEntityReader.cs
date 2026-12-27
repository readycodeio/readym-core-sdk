using LiteNetLib.Utils;
using Microsoft.Extensions.Logging;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Entities;

namespace ReadyM.SDK.Events;

internal sealed class NetworkedEventEntityReader(IEntityApi api, ILogger logger) : INetworkedEventEntityReader
{
    public bool TryRead<T>(NetDataReader reader, out T shape, string networkEvent, string member)
        where T : struct, IArchetypeQueryable
        => RpcEntitySerializationHelper.TryRead(api, logger, reader, out shape, networkEvent, member);

    public bool TryReadOptional<T>(NetDataReader reader, out T? shape, string networkEvent, string member)
        where T : struct, IArchetypeQueryable
        => RpcEntitySerializationHelper.TryReadOptional(api, logger, reader, out shape, networkEvent, member);
}
