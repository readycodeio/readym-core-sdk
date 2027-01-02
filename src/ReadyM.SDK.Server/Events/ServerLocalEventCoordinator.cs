using ReadyM.Api.Idents;
using ReadyM.SDK.Attributes;
using ReadyM.SDK.Events;

namespace ReadyM.SDK.Server.Events;

internal sealed class ServerLocalEventCoordinator<T>(IEnumerable<IGameEventHandlers<T>> handlers)
    : GameEventCoordinatorBase<T>(handlers), IServerGameEventCoordinator<T>
    where T : struct, IGameEvent
{
    public void Raise(T gameEvent, PlayerId origin) => RaiseIn(gameEvent, origin, DimensionId.Main);

    public void RaiseIn(T gameEvent, PlayerId origin, DimensionId dimension)
    {
        var context = new EventContext(origin, false, new EventCancellation(), dimension);
        if (AcceptOnServer(ref gameEvent, context))
            ApplyAndObserve(ref gameEvent, context);
        else
            RunStage(Stage.Rejected, ref gameEvent, context);
    }
}
