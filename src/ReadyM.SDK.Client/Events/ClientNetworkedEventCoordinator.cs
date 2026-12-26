using Friflo.Engine.ECS;
using LiteNetLib.Utils;
using ReadyM.Api.DI;
using ReadyM.Api.Helpers;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.Client;
using ReadyM.Api.Multiplayer.Protocol;
using ReadyM.SDK.Attributes;
using ReadyM.SDK.Events;

namespace ReadyM.SDK.Client.Events;

/// <summary>
/// Receives one event from the server and runs every mod's Apply and Observe, or their Rejected, on the ECS thread
/// whichever thread the relay delivered it on.
/// </summary>
internal sealed class ClientNetworkedEventCoordinator<T>(
    INetworkedEventContract<T> contract,
    IEnumerable<INetworkedEventHandlers<T>> handlers,
    IRpcClient relay,
    INetworkedEventEntityReader entities,
    PredictedRaiseRegistry predictedRaises,
    PendingActionScheduler<CommandBufferSynced> ecsScheduler)
    : NetworkedEventCoordinatorBase<T>(handlers), IHostedService
    where T : struct, INetworkedEvent
{
    // Kept, because the relay removes a handler by delegate identity
    private Action<ServerEventHeader, NetDataReader>? _onMessageReceived;

    public void OnScopeStart()
    {
        _onMessageReceived = OnMessageReceived;
        relay.AddServerRpcMessageHandler(contract.Code, _onMessageReceived);
    }

    public void Dispose()
    {
        if (_onMessageReceived is { } handler)
            relay.RemoveServerRpcMessageHandler(contract.Code, handler);

        _onMessageReceived = null;
    }

    // Read there too, since reading an event's entity members looks them up in the world
    private void OnMessageReceived(ServerEventHeader header, NetDataReader reader)
        => ecsScheduler.Schedule(static (_, self, reader0) => self.Receive(reader0), this, ecsScheduler.MakeSafe(reader));

    private void Receive(NetDataReader reader)
    {
        if (!NetworkedEventHeader.TryRead(reader, out var eventHeader)
            || !contract.TryRead(entities, reader, out var networkEvent))
            return;

        if (eventHeader.Refused)
        {
            OnRefusalReceived(ref networkEvent, reader, eventHeader.Origin);
            return;
        }

        var context = new EventContext(eventHeader.Origin, eventHeader.Origin == relay.PlayerId, new EventCancellation(), DimensionId.Invalid);
        RunStage(Stage.Apply, ref networkEvent, context);
        RunStage(Stage.Observe, ref networkEvent, context);
    }

    private void OnRefusalReceived(ref T networkEvent, NetDataReader reader, PlayerId origin)
    {
        predictedRaises.RollBackRefused(contract.Code);

        var cancellation = EventCancellation.Cancelled(reader.GetString(), contract.ReadReason(reader));
        RunStage(Stage.Rejected, ref networkEvent, new EventContext(origin, origin == relay.PlayerId, cancellation, DimensionId.Invalid));
    }
}
