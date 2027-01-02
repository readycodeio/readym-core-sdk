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
    public void Raise<T>(T networkEvent) where T : struct, IGameEvent
        => RaiseAs(PlayerId.Server, networkEvent);

    public void RaiseAs<T>(PlayerId origin, T networkEvent) where T : struct, IGameEvent
    {
        if (!IsOnWorldThread())
            throw new EventRaisedOffEcsThreadException(typeof(T));

        Coordinator<T>().Raise(networkEvent, origin);
    }

    public void RaiseIn<T>(DimensionId dimension, T networkEvent) where T : struct, IGameEvent
    {
        if (!IsOnWorldThread())
            throw new EventRaisedOffEcsThreadException(typeof(T));

        Coordinator<T>().RaiseIn(networkEvent, PlayerId.Server, dimension);
    }

    private IServerGameEventCoordinator<T> Coordinator<T>() where T : struct, IGameEvent
        => (IServerGameEventCoordinator<T>)routes.For<T>();

    private bool IsOnWorldThread()
        => entityApi is ModServerEntityApi server
            ? server.IsOnWorldThread
            : throw new InvalidOperationException(
                $"{entityApi.GetType().Name} cannot tell which thread the world runs on.");
}
