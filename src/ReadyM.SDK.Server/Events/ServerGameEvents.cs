using ReadyM.Api.Idents;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Events;
using ReadyM.SDK.Server.Entities;

namespace ReadyM.SDK.Server.Events;

/// <summary>Raises events from server code through the coordinators bound at startup.</summary>
internal sealed class ServerGameEvents(GameEventRoutes routes, IEntityApi entityApi)
#pragma warning disable CS0618 // A mod may still ask for them by the former names
    : IServerGameEvents, IServerNetworkedEvents
#pragma warning restore CS0618
{
    public void Raise<T>(T gameEvent) where T : struct, IGameEvent
        => RaiseAs(PlayerId.Server, gameEvent);

    public void RaiseAs<T>(PlayerId origin, T gameEvent) where T : struct, IGameEvent
    {
        if (!IsOnWorldThread())
            throw new EventRaisedOffEcsThreadException(typeof(T));

        Coordinator<T>().Raise(gameEvent, origin);
    }

    public void RaiseIn<T>(DimensionId dimension, T gameEvent) where T : struct, IGameEvent
    {
        if (!IsOnWorldThread())
            throw new EventRaisedOffEcsThreadException(typeof(T));

        Coordinator<T>().RaiseIn(gameEvent, PlayerId.Server, dimension);
    }

    private IServerGameEventCoordinator<T> Coordinator<T>() where T : struct, IGameEvent
        => (IServerGameEventCoordinator<T>)routes.For<T>();

    private bool IsOnWorldThread()
        => entityApi is ModServerEntityApi server
            ? server.IsOnWorldThread
            : throw new InvalidOperationException(
                $"{entityApi.GetType().Name} cannot tell which thread the world runs on.");
}
