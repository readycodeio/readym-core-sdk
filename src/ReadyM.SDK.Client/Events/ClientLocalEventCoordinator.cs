using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.Client;
using ReadyM.SDK.Events;

namespace ReadyM.SDK.Client.Events;

internal sealed class ClientLocalEventCoordinator<T>(IEnumerable<IGameEventHandlers<T>> handlers, IRpcClient relay)
    : GameEventCoordinatorBase<T>(handlers), IClientGameEventCoordinator<T>, INetworkedEventRaise
    where T : struct, IGameEvent
{
    public INetworkedEventRaise Raise(T gameEvent, double now)
    {
        var context = new EventContext(relay.PlayerId ?? PlayerId.Invalid, true, new EventCancellation(), DimensionId.Invalid);
        ApplyAndObserve(ref gameEvent, context);
        return this;
    }

    INetworkedEventRaise INetworkedEventRaise.Predicting(Action prediction)
        => throw new InvalidOperationException($"Local event {typeof(T).Name} cannot be predicted.");

    INetworkedEventRaise INetworkedEventRaise.Rollback(Action rollback)
        => throw new InvalidOperationException($"Local event {typeof(T).Name} cannot be rolled back.");
}
