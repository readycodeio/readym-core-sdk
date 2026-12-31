using LiteNetLib.Utils;
using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.ECS.Managers;
using ReadyM.Api.Multiplayer.Interning;
using ReadyM.Api.Multiplayer.Protocol;
using ReadyM.Api.Multiplayer.RPC;
using ReadyM.Api.Multiplayer.Serialization;
using ReadyM.Relay.Server.Sdk.Rpc;
using ReadyM.SDK.Attributes;
using ReadyM.SDK.Events;

namespace ReadyM.SDK.Server.Events;

/// <summary>
/// Receives one event, from a client or from server code, checks its policy, runs every mod's handlers, and sends
/// it to its audience or the refusal back to its origin.
/// </summary>
internal sealed class ServerNetworkedEventCoordinator<T>(
    INetworkedEventContract<T> contract,
    IEnumerable<INetworkedEventHandlers<T>> handlers,
    RpcApi relay,
    INetworkedEventEntityReader entities,
    ServerNetworkedEventPolicy policy,
    ServerNetworkedEventScopes scopes,
    ServerNetworkedEventSender sender,
    IInternedStringIndex internedStrings,
    INetworkedEntityManager networkedEntities,
    ILogger logger,
    RpcContractRegistry rpcContracts)
    : NetworkedEventCoordinatorBase<T>(contract, handlers, rpcContracts), IHostedService, IServerNetworkedEventCoordinator
    where T : struct, INetworkedEvent
{
    /// <summary>What <see cref="EventContext.CancelledBy"/> says when the policy refused the event.</summary>
    private const string PolicyCancellerName = "policy";

    private readonly NetworkSerializationContext _context = new(internedStrings, networkedEntities, logger, typeof(T).Name);

    // Kept, because the relay removes a handler by delegate identity
    private Action<ServerEventHeader, DimensionId, NetDataReader>? _onMessageReceived;

    public Type EventType => typeof(T);

    public void OnScopeStart()
    {
        _onMessageReceived = OnMessageReceived;
        relay.AddServerRpcMessageHandler(Code, _onMessageReceived);
    }

    public void Dispose()
    {
        if (_onMessageReceived is { } handler)
            relay.RemoveServerRpcMessageHandler(Code, handler);

        _onMessageReceived = null;
    }

    /// <summary>
    /// Raises the event from server code as <paramref name="origin"/>. The policy is not checked. It is in its
    /// subject's dimension, else in the dimension of the place it names, else in the main one.
    /// </summary>
    public void Raise(T networkEvent, PlayerId origin)
        => Dispatch(networkEvent, origin, checkPolicy: false, DimensionOf(in networkEvent));

    /// <summary>
    /// Raises the event from server code as <paramref name="origin"/> in <paramref name="dimension"/>. The policy is
    /// not checked. Throws when its subject, or the place it names, is in another dimension.
    /// </summary>
    public void RaiseIn(T networkEvent, PlayerId origin, DimensionId dimension)
    {
        if (contract.Subject(in networkEvent) is { } subject && scopes.DimensionOf(subject) is var ofSubject
            && ofSubject != dimension)
        {
            throw new ArgumentException(
                $"{typeof(T).Name} was raised in {dimension}, but its subject is in {ofSubject}.", nameof(dimension));
        }

        if (contract.TryArea(in networkEvent, out var area) && area.Dimension != dimension
            || contract.TryCell(in networkEvent, out var cell) && cell.Dimension != dimension)
        {
            throw new ArgumentException(
                $"{typeof(T).Name} was raised in {dimension}, but names a place in another dimension.", nameof(dimension));
        }

        Dispatch(networkEvent, origin, checkPolicy: false, dimension);
    }

    // The dimension is the sender's current one, as the relay passes it
    private void OnMessageReceived(ServerEventHeader header, DimensionId dimension, NetDataReader reader)
    {
        if (contract.TryRead(entities, reader, in _context, out var networkEvent))
            Dispatch(networkEvent, header.Sender, checkPolicy: true, dimension);
    }

    private DimensionId DimensionOf(in T networkEvent)
    {
        if (contract.Subject(in networkEvent) is { } subject)
            return scopes.DimensionOf(subject);
        if (contract.TryArea(in networkEvent, out var area))
            return area.Dimension;
        if (contract.TryCell(in networkEvent, out var cell))
            return cell.Dimension;

        return DimensionId.Main;
    }

    /// <param name="dimension">Where the origin is; names the area or cell the event names by id.</param>
    internal void Dispatch(T networkEvent, PlayerId origin, bool checkPolicy, DimensionId dimension)
    {
        if (checkPolicy && !policy.Allows(
                contract.Policy,
                contract.Subject(in networkEvent),
                contract.TryArea(in networkEvent, out var area) ? area : null,
                contract.TryCell(in networkEvent, out var cell) ? cell : null,
                origin,
                dimension))
        {
            Refuse(ref networkEvent, new EventContext(origin, false, EventCancellation.Cancelled(PolicyCancellerName, null), dimension));
            return;
        }

        var context = new EventContext(origin, false, new EventCancellation(), dimension);
        RunStage(Stage.Validate, ref networkEvent, context);
        RunStage(Stage.Filter, ref networkEvent, context);

        if (context.IsCancelled)
        {
            Refuse(ref networkEvent, context);
            return;
        }

        RunStage(Stage.Apply, ref networkEvent, context);
        RunStage(Stage.Observe, ref networkEvent, context);

        if (TryResolveAudience(in networkEvent, out var audience))
            sender.SendAccepted(Code, audience, origin, Serialize(in networkEvent));
    }

    private void Refuse(ref T networkEvent, EventContext context)
    {
        var payload = Serialize(in networkEvent);
        payload.Put(context.CancelledBy);
        contract.WriteReason(payload, in _context, context.CancellationReason);

        sender.SendRefusal(Code, context.Origin, payload);
        RunStage(Stage.Rejected, ref networkEvent, context);
    }

    /// <summary>
    /// Who hears an accepted event. False for a server-scoped event, and for an event in an area or cell that
    /// neither names one nor has a subject in one.
    /// </summary>
    private bool TryResolveAudience(in T networkEvent, out EventAudience audience)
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
                audience = EventAudience.Single(contract.Target(in networkEvent));
                return true;

            case EventScope.Area:
                if (contract.TryArea(in networkEvent, out var area))
                    audience = EventAudience.InArea(area);
                else if (contract.Subject(in networkEvent) is { } inArea && scopes.TryFindAreaOf(inArea, out area))
                    audience = EventAudience.InArea(area);
                else
                    return false;

                return true;

            case EventScope.Cell:
                if (contract.TryCell(in networkEvent, out var cell))
                    audience = EventAudience.InCell(cell);
                else if (contract.Subject(in networkEvent) is { } inCell && scopes.TryFindCellOf(inCell, out cell))
                    audience = EventAudience.InCell(cell);
                else
                    return false;

                return true;

            default:
                throw new ArgumentOutOfRangeException(
                    nameof(networkEvent), contract.Scope, "Unhandled networked event scope.");
        }
    }

    private NetDataWriter Serialize(in T networkEvent)
    {
        var writer = new NetDataWriter();
        networkEvent.WriteNetwork(writer, in _context);

        return writer;
    }
}
