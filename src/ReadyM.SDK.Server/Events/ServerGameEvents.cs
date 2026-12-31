using ReadyM.Api.Idents;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Events;
using ReadyM.SDK.Server.Entities;

namespace ReadyM.SDK.Server.Events;

/// <summary>
/// Raises events from server code, running their stages here and now, through each event's coordinator, all handed in,
/// so it holds no container to look one up in (every coordinator is a hosted service, already built by then).
/// </summary>
internal sealed class ServerGameEvents(IEnumerable<IServerNetworkedEventCoordinator> coordinators, IEntityApi entityApi)
#pragma warning disable CS0618 // A mod may still ask for them by the former names
    : IServerGameEvents, IServerNetworkedEvents
#pragma warning restore CS0618
{
    // Each event's coordinator by its event type, built once at construction, as EntityHandlerRegistry builds its tables
    private readonly Dictionary<Type, IServerNetworkedEventCoordinator> _coordinators = coordinators.ToDictionary(coordinator => coordinator.EventType);

    public void Raise<T>(T networkEvent) where T : struct, INetworkedEvent
        => RaiseAs(PlayerId.Server, networkEvent);

    public void RaiseAs<T>(PlayerId origin, T networkEvent) where T : struct, INetworkedEvent
    {
        if (!IsOnWorldThread())
            throw new EventRaisedOffEcsThreadException(typeof(T));

        Coordinator<T>().Raise(networkEvent, origin);
    }

    public void RaiseIn<T>(DimensionId dimension, T networkEvent) where T : struct, INetworkedEvent
    {
        if (!IsOnWorldThread())
            throw new EventRaisedOffEcsThreadException(typeof(T));

        Coordinator<T>().RaiseIn(networkEvent, PlayerId.Server, dimension);
    }

    // The event's coordinator; an event no walked assembly declares throws, naming it
    private ServerNetworkedEventCoordinator<T> Coordinator<T>() where T : struct, INetworkedEvent
        => _coordinators.TryGetValue(typeof(T), out var coordinator)
            ? (ServerNetworkedEventCoordinator<T>)coordinator
            : throw new InvalidOperationException($"{typeof(T).Name} is not a networked event any walked assembly declares.");

    private bool IsOnWorldThread()
        => entityApi is ModServerEntityApi server
            ? server.IsOnWorldThread
            : throw new InvalidOperationException(
                $"{entityApi.GetType().Name} cannot tell which thread the world runs on.");
}
