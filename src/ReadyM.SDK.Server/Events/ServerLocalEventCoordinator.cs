using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.ECS;
using ReadyM.SDK.Attributes;
using ReadyM.SDK.Events;

namespace ReadyM.SDK.Server.Events;

internal sealed class ServerLocalEventCoordinator<T>(IEnumerable<IGameEventHandlers<T>> handlers, GameEventQueue queue)
    : GameEventCoordinatorBase<T>(handlers), IServerGameEventCoordinator<T>
    where T : struct, IGameEvent
{
    private Action<(T Event, PlayerId Origin, DimensionId Dimension)>? _enqueue;

    public void Raise(T gameEvent, PlayerId origin) => RaiseIn(gameEvent, origin, DimensionId.Main);

    public void RaiseIn(T gameEvent, PlayerId origin, DimensionId dimension)
    {
        _enqueue ??= queue.Bind<(T, PlayerId, DimensionId)>(Dispatch);
        _enqueue((gameEvent, origin, dimension));
    }

    private void Dispatch((T Event, PlayerId Origin, DimensionId Dimension) item)
    {
        var context = new EventContext(item.Origin, false, new EventCancellation(), item.Dimension);
        if (AcceptOnServer(ref item.Event, context))
            ApplyAndObserve(ref item.Event, context);
        else
            RunStage(Stage.Rejected, ref item.Event, context);
    }
}
