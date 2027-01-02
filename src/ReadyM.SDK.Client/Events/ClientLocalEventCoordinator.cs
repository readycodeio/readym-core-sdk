using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.Client;
using ReadyM.Api.Multiplayer.ECS;
using ReadyM.SDK.Events;

namespace ReadyM.SDK.Client.Events;

internal sealed class ClientLocalEventCoordinator<T>(IEnumerable<IGameEventHandlers<T>> handlers, IRpcClient relay, GameEventQueue queue)
    : GameEventCoordinatorBase<T>(handlers), IClientGameEventCoordinator<T>, INetworkedEventRaise
    where T : struct, IGameEvent
{
    private Action<(T Event, PlayerId Origin)>? _enqueue;

    public INetworkedEventRaise Raise(T gameEvent, double now)
    {
        _enqueue ??= queue.Bind<(T, PlayerId)>(Dispatch);
        _enqueue((gameEvent, relay.PlayerId ?? PlayerId.Invalid));
        return this;
    }

    private void Dispatch((T Event, PlayerId Origin) item)
    {
        var context = new EventContext(item.Origin, true, new EventCancellation(), DimensionId.Invalid);
        ApplyAndObserve(ref item.Event, context);
    }

    INetworkedEventRaise INetworkedEventRaise.Predicting(Action prediction)
        => throw new InvalidOperationException($"Local event {typeof(T).Name} cannot be predicted.");

    INetworkedEventRaise INetworkedEventRaise.Rollback(Action rollback)
        => throw new InvalidOperationException($"Local event {typeof(T).Name} cannot be rolled back.");
}
