using ReadyM.Api.Idents;
using ReadyM.SDK.Events;

namespace ReadyM.SDK.Server.Events;

/// <summary>Raises one event type from server code, optionally in a specified dimension.</summary>
internal interface IServerGameEventCoordinator<T> : IGameEventCoordinator where T : struct, IGameEvent
{
    void Raise(T gameEvent, PlayerId origin);
    void RaiseIn(T gameEvent, PlayerId origin, DimensionId dimension);
}
