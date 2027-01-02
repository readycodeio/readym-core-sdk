using Friflo.Engine.ECS;
using LiteNetLib;
using LiteNetLib.Utils;
using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;
using ReadyM.Api.Helpers;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.Client;
using ReadyM.Api.Multiplayer.ECS;
using ReadyM.Api.Multiplayer.ECS.Managers;
using ReadyM.Api.Multiplayer.Extensions;
using ReadyM.Api.Multiplayer.Interning;
using ReadyM.Api.Multiplayer.Protocol;
using ReadyM.Api.Multiplayer.Serialization;
using ReadyM.SDK.Attributes;

namespace ReadyM.SDK.Events;

/// <summary>
/// Receives one event from the server and runs every mod's Apply and Observe, or their Rejected, on the ECS thread.
/// The relay delivers it on the network thread.
/// </summary>
internal sealed class ClientNetworkedEventCoordinator<T>(
    INetworkedEventContract<T> contract,
    IEnumerable<IGameEventHandlers<T>> handlers,
    IRpcClient relay,
    INetworkedEventEntityReader entities,
    PredictedRaiseRegistry predictedRaises,
    IInternedStringIndex internedStrings,
    INetworkedEntityManager networkedEntities,
    ILogger logger,
    PendingActionScheduler<CommandBufferSynced> ecsScheduler,
    GameEventQueue queue)
    : GameEventCoordinatorBase<T>(handlers), IHostedService, IClientGameEventCoordinator<T>
    where T : struct, INetworkedEvent
{
    private readonly NetworkSerializationContext _context = new(internedStrings, networkedEntities, logger, typeof(T).Name);

    // Kept, because the relay removes a handler by delegate identity
    private Action<ServerEventHeader, NetDataReader>? _onMessageReceived;
    private Action<T>? _enqueueSend;
    private Action<(T Event, EventContext Context)>? _enqueueReceived;

    public INetworkedEventRaise Raise(T gameEvent, double now)
    {
        _enqueueSend ??= queue.Bind<T>(Send);
        _enqueueSend(gameEvent);
        return predictedRaises.StartRaise(gameEvent.Code, now);
    }

    private void Send(T gameEvent)
    {
        var message = RelayMessage.ToServer(gameEvent.Code, DeliveryMethod.ReliableOrdered);
        gameEvent.WriteNetwork(message.Writer, in _context);
        relay.SendMessage(message);
    }

    public void OnScopeStart()
    {
        _onMessageReceived = OnMessageReceived;
        relay.AddServerRpcMessageHandler(contract.Code, _onMessageReceived, takesOwnership: true);
    }

    public void Dispose()
    {
        if (_onMessageReceived is { } handler)
            relay.RemoveServerRpcMessageHandler(contract.Code, handler);

        _onMessageReceived = null;
    }

    // Read on the ECS thread too, since reading an event's entity members looks them up in the world. The reader goes
    // there with the event, and is released there.
    private void OnMessageReceived(ServerEventHeader header, NetDataReader reader)
        => ecsScheduler.Schedule(static (_, self, reader0) =>
        {
            try
            {
                self.Receive(reader0);
            }
            finally
            {
                reader0.Release();
            }
        }, this, reader);

    private void Receive(NetDataReader reader)
    {
        if (!NetworkedEventHeader.TryRead(reader, out var eventHeader)
            || !contract.TryRead(entities, reader, in _context, out var networkEvent))
            return;

        var cancellation = eventHeader.Refused
            ? EventCancellation.Cancelled(reader.GetString(), contract.ReadReason(reader, in _context))
            : new EventCancellation();
        var context = new EventContext(eventHeader.Origin, eventHeader.Origin == relay.PlayerId, cancellation, DimensionId.Invalid);
        _enqueueReceived ??= queue.Bind<(T, EventContext)>(Dispatch);
        _enqueueReceived((networkEvent, context));
    }

    private void Dispatch((T Event, EventContext Context) item)
    {
        if (!item.Context.IsCancelled)
        {
            ApplyAndObserve(ref item.Event, item.Context);
            return;
        }

        predictedRaises.RollBackRefused(contract.Code);
        RunStage(Stage.Rejected, ref item.Event, item.Context);
    }
}
