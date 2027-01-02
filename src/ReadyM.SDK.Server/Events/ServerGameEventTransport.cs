using LiteNetLib.Utils;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.Protocol;
using ReadyM.Api.Multiplayer.Protocol.Enums;
using ReadyM.Relay.Server.Sdk.Rpc;
using ReadyM.SDK.Attributes;
using ReadyM.SDK.Events;

namespace ReadyM.SDK.Server.Events;

internal sealed class ServerGameEventTransport(
    GameEventRegistry registry,
    RpcApi relay,
    INetworkedEventEntityReader entities,
    ServerNetworkedEventPolicy policy,
    ServerEventScopes scopes,
    ServerNetworkedEventSender sender) : IGameEventTransport
{
    private readonly Dictionary<RelayMessageCode, Action<ServerEventHeader, DimensionId, NetDataReader>> _subscriptions = [];

    public void OnScopeStart() => registry.Subscribe(this);

    public void Subscribe<T>(NetworkedGameEventAccess<T> access) where T : struct, INetworkedEvent
    {
        var code = access.Contract.Code;
        _subscriptions.Add(code, (header, dimension, reader) => Receive(access, header, dimension, reader));
        relay.AddServerRpcMessageHandler(code, _subscriptions[code]);
    }

    public void Dispose()
    {
        foreach (var subscription in _subscriptions)
            relay.RemoveServerRpcMessageHandler(subscription.Key, subscription.Value);

        _subscriptions.Clear();
    }

    private void Receive<T>(NetworkedGameEventAccess<T> access, ServerEventHeader header, DimensionId dimension, NetDataReader reader)
        where T : struct, INetworkedEvent
    {
        var contract = access.Contract;
        if (!contract.TryRead(entities, reader, in access.Serialization, out var gameEvent))
            return;

        // Later messages in this pass can transfer ownership or change the master client.
        var allowed = policy.Allows(
            contract.Replication,
            contract.Subject(in gameEvent),
            contract.TryArea(in gameEvent, out var area) ? area : null,
            contract.TryCell(in gameEvent, out var cell) ? cell : null,
            header.Sender,
            dimension);
        var cancellation = allowed ? new EventCancellation() : EventCancellation.Cancelled("policy", null);
        access.Enqueue(gameEvent, new EventContext(header.Sender, false, cancellation, dimension)
        {
            OriginConnection = scopes.ConnectionOf(header.Sender),
        });
    }

    public void Publish<T>(NetworkedGameEventAccess<T> access, T gameEvent, EventContext delivery) where T : struct, INetworkedEvent
    {
        var contract = access.Contract;
        if (delivery.IsCancelled)
        {
            if (delivery.OriginConnection == 0 || delivery.OriginConnection != scopes.ConnectionOf(delivery.Origin))
                return;

            var payload = Serialize(access, gameEvent);
            payload.Put(delivery.CancelledBy);
            contract.WriteReason(payload, in access.Serialization, delivery.CancellationReason);
            sender.SendRefusal(contract.Code, delivery.Origin, payload);
        }
        else if (TryResolveAudience(contract, in gameEvent, out var audience))
        {
            sender.SendAccepted(contract.Code, audience, delivery.Origin, Serialize(access, gameEvent));
        }
    }

    /// <summary>
    /// Who hears an accepted event. False for a server-scoped event, and for an event in an area or cell that
    /// neither names one nor has a subject in one.
    /// </summary>
    private bool TryResolveAudience<T>(INetworkedEventContract<T> contract, in T gameEvent, out EventAudience audience)
        where T : struct, INetworkedEvent
    {
        audience = default;

        switch (contract.Scope)
        {
            case EventScope.Server:
                return false;

            case EventScope.Global:
                audience = EventAudience.Global;
                return true;

            case EventScope.Single:
                audience = EventAudience.Single(contract.Target(in gameEvent));
                return true;

            case EventScope.Area:
                if (contract.TryArea(in gameEvent, out var area))
                    audience = EventAudience.InArea(area);
                else if (contract.Subject(in gameEvent) is { } inArea && scopes.TryFindAreaOf(inArea, out area))
                    audience = EventAudience.InArea(area);
                else
                    return false;

                return true;

            case EventScope.Cell:
                if (contract.TryCell(in gameEvent, out var cell))
                    audience = EventAudience.InCell(cell);
                else if (contract.Subject(in gameEvent) is { } inCell && scopes.TryFindCellOf(inCell, out cell))
                    audience = EventAudience.InCell(cell);
                else
                    return false;

                return true;

            default:
                throw new ArgumentOutOfRangeException(
                    nameof(gameEvent), contract.Scope, "Unhandled networked event scope.");
        }
    }

    private static NetDataWriter Serialize<T>(NetworkedGameEventAccess<T> access, T gameEvent) where T : struct, INetworkedEvent
    {
        var writer = new NetDataWriter();
        gameEvent.WriteNetwork(writer, in access.Serialization);

        return writer;
    }
}
