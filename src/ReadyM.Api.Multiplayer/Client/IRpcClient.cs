using System;
using LiteNetLib.Utils;
using ReadyM.Api.Multiplayer.ECS.Managers;
using ReadyM.Api.Multiplayer.Extensions;
using ReadyM.Api.Multiplayer.Protocol;
using ReadyM.Api.Multiplayer.Protocol.Enums;

namespace ReadyM.Api.Multiplayer.Client;

/// <exclude />
/// <summary>
/// Used internally in generated RPC handlers to handle sending and receiving RPC messages.
/// The type is public because it is used in mod-generated code, but it is not intended for direct use by mod developers.
/// </summary>
/// <remarks>
/// Every handler is called on the network thread, and says with <c>takesOwnership</c> what it does with the reader:
/// <list type="bullet">
/// <item>False: it reads during the call only, and never releases the reader. These handlers are called first.</item>
/// <item>True: it may keep the reader and move its work to another thread, and calls
/// <see cref="NetDataReaderExtensions.Release"/> once when it is done reading, on whichever thread that is.</item>
/// </list>
/// </remarks>
public interface IRpcClient : IPlayerIdProvider
{
    void AddClientRpcMessageHandler(RelayMessageCode eventCode, Action<CustomRelayEventHeader, NetDataReader> handler, bool takesOwnership);
    void AddClientRpcMessageHandler(RelayMessageCode minEventCode, RelayMessageCode maxEventCode, Action<CustomRelayEventHeader, NetDataReader> handler, bool takesOwnership);
    void RemoveClientRpcMessageHandler(RelayMessageCode eventCode, Action<CustomRelayEventHeader, NetDataReader> handler);
    void RemoveClientRpcMessageHandler(RelayMessageCode minEventCode, RelayMessageCode maxEventCode, Action<CustomRelayEventHeader, NetDataReader> handler);
    void AddServerRpcMessageHandler(RelayMessageCode eventCode, Action<ServerEventHeader, NetDataReader> handler, bool takesOwnership);
    void RemoveServerRpcMessageHandler(RelayMessageCode eventCode, Action<ServerEventHeader, NetDataReader> handler);
    void SendMessage(RelayMessage message);
}