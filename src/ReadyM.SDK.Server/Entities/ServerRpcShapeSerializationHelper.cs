using System.ComponentModel;
using LiteNetLib.Utils;
using Microsoft.Extensions.Logging;
using ReadyM.Relay.Server.Sdk.Rpc;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Entities;

namespace ReadyM.SDK.Server.Entities;

/// <exclude />
/// <summary>
/// How generated server RPC code reads an archetype or a mixin. <see cref="RpcShapeSerializationHelper"/> does the rest; its reads
/// take the client's handler base, which the server's is not.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class ServerRpcShapeSerializationHelper
{
    /// <inheritdoc cref="RpcShapeSerializationHelper.TryRead{T}(ReadyM.Api.Multiplayer.RPC.RpcBase, NetDataReader, out T, out bool, LogLevel, string, string)"/>
    public static bool TryRead<T>(
        ServerRpcHandlersBase handlers, NetDataReader reader, out T shape, out bool valid,
        LogLevel invalidLevel = LogLevel.None, string handler = "", string parameter = "")
        where T : struct, IArchetypeQueryable
        => RpcShapeSerializationHelper.TryRead(handlers.Entities, handlers.Logger, reader, out shape, out valid, invalidLevel, handler, parameter);

    /// <inheritdoc cref="RpcShapeSerializationHelper.TryReadOptional{T}(ReadyM.Api.Multiplayer.RPC.RpcBase, NetDataReader, out T?, out bool, LogLevel, string, string)"/>
    public static bool TryReadOptional<T>(
        ServerRpcHandlersBase handlers, NetDataReader reader, out T? shape, out bool valid,
        LogLevel invalidLevel = LogLevel.None, string handler = "", string parameter = "")
        where T : struct, IArchetypeQueryable
        => RpcShapeSerializationHelper.TryReadOptional(handlers.Entities, handlers.Logger, reader, out shape, out valid, invalidLevel, handler, parameter);
}
