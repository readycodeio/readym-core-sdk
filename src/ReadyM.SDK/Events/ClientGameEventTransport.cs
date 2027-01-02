using Friflo.Engine.ECS;
using LiteNetLib;
using LiteNetLib.Utils;
using ReadyM.Api.Helpers;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.Client;
using ReadyM.Api.Multiplayer.Extensions;
using ReadyM.Api.Multiplayer.Protocol;
using ReadyM.Api.Multiplayer.Protocol.Enums;

namespace ReadyM.SDK.Events;

internal sealed class ClientGameEventTransport(
    GameEventRegistry registry,
    IRpcClient relay,
    INetworkedEventEntityReader entities,
    PredictedRaiseRegistry predictedRaises,
    PendingActionScheduler<CommandBufferSynced> ecsScheduler) : IGameEventTransport
{
    // The code includes the offset assigned by the RPC host. Removal also needs the same delegate instance.
    private readonly Dictionary<RelayMessageCode, Action<ServerEventHeader, NetDataReader>> _subscriptions = [];

    public void OnScopeStart() => registry.Subscribe(this);

    public void Subscribe<T>(NetworkedGameEventAccess<T> access) where T : struct, INetworkedEvent
    {
        var code = access.Contract.Code;
        _subscriptions.Add(code, Receive);
        relay.AddServerRpcMessageHandler(code, _subscriptions[code], takesOwnership: true);

        // Reading an entity looks it up in the world. Transfer reader ownership to the ECS thread too.
        void Receive(ServerEventHeader header, NetDataReader reader)
            => ecsScheduler.Schedule(static (_, state, message) =>
            {
                try
                {
                    state.Transport.Read(state.Access, message);
                }
                finally
                {
                    message.Release();
                }
            }, (Transport: this, Access: access), reader);
    }

    public void Dispose()
    {
        foreach (var subscription in _subscriptions)
            relay.RemoveServerRpcMessageHandler(subscription.Key, subscription.Value);

        _subscriptions.Clear();
    }

    private void Read<T>(NetworkedGameEventAccess<T> access, NetDataReader reader) where T : struct, INetworkedEvent
    {
        var contract = access.Contract;
        if (!NetworkedEventHeader.TryRead(reader, out var header)
            || !contract.TryRead(entities, reader, in access.Serialization, out var gameEvent))
            return;

        var cancellation = header.Refused
            ? EventCancellation.Cancelled(reader.GetString(), contract.ReadReason(reader, in access.Serialization))
            : new EventCancellation();
        access.Enqueue(gameEvent, new EventContext(header.Origin, header.Origin == relay.PlayerId, cancellation, DimensionId.Invalid));
    }

    public void Publish<T>(NetworkedGameEventAccess<T> access, T gameEvent, EventContext? context) where T : struct, INetworkedEvent
    {
        if (context is { IsCancelled: true })
        {
            predictedRaises.RollBackRefused(access.Contract.Code);
            return;
        }

        var message = RelayMessage.ToServer(access.Contract.Code, DeliveryMethod.ReliableOrdered);
        gameEvent.WriteNetwork(message.Writer, in access.Serialization);
        relay.SendMessage(message);
    }
}
