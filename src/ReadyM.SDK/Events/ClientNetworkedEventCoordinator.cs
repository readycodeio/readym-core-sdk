using LiteNetLib.Utils;
using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.Client;
using ReadyM.Api.Multiplayer.ECS.Managers;
using ReadyM.Api.Multiplayer.Interning;
using ReadyM.Api.Multiplayer.Protocol;
using ReadyM.Api.Multiplayer.Serialization;
using ReadyM.SDK.Attributes;

namespace ReadyM.SDK.Events;

/// <summary>
/// Receives one event from the server and runs every mod's Apply and Observe, or their Rejected, on the ECS thread,
/// where the relay delivers it.
/// </summary>
internal sealed class ClientNetworkedEventCoordinator<T>(
    INetworkedEventContract<T> contract,
    IEnumerable<INetworkedEventHandlers<T>> handlers,
    IRpcClient relay,
    INetworkedEventEntityReader entities,
    PredictedRaiseRegistry predictedRaises,
    IInternedStringIndex internedStrings,
    INetworkedEntityManager networkedEntities,
    ILogger logger)
    : NetworkedEventCoordinatorBase<T>(handlers), IHostedService
    where T : struct, INetworkedEvent
{
    private readonly NetworkSerializationContext _context = new(internedStrings, networkedEntities, logger, typeof(T).Name);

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

    private void OnMessageReceived(ServerEventHeader header, NetDataReader reader)
    {
        if (!NetworkedEventHeader.TryRead(reader, out var eventHeader)
            || !contract.TryRead(entities, reader, in _context, out var networkEvent))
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

        var cancellation = EventCancellation.Cancelled(reader.GetString(), contract.ReadReason(reader, in _context));
        RunStage(Stage.Rejected, ref networkEvent, new EventContext(origin, origin == relay.PlayerId, cancellation, DimensionId.Invalid));
    }
}
