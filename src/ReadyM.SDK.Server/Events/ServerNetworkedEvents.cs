using ReadyM.Api.Idents;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Events;
using ReadyM.SDK.Server.Entities;

namespace ReadyM.SDK.Server.Events;

/// <summary>
/// Raises events from server code, running their stages here and now, through each event's coordinator.
/// </summary>
internal sealed class ServerNetworkedEvents(ServerNetworkedEventSynchronizer synchronizer, IEntityApi entityApi) : IServerNetworkedEvents
{
    public void Raise<T>(T networkEvent) where T : struct, INetworkedEvent
        => RaiseAs(PlayerId.Server, networkEvent);

    public void RaiseAs<T>(PlayerId origin, T networkEvent) where T : struct, INetworkedEvent
    {
        if (!IsOnWorldThread())
            throw new EventRaisedOffEcsThreadException(typeof(T));

        synchronizer.GetCoordinator<T>().Raise(networkEvent, origin);
    }

    public void RaiseIn<T>(DimensionId dimension, T networkEvent) where T : struct, INetworkedEvent
    {
        if (!IsOnWorldThread())
            throw new EventRaisedOffEcsThreadException(typeof(T));

        synchronizer.GetCoordinator<T>().RaiseIn(networkEvent, PlayerId.Server, dimension);
    }

    private bool IsOnWorldThread()
        => entityApi is ModServerEntityApi server
            ? server.IsOnWorldThread
            : throw new InvalidOperationException(
                $"{entityApi.GetType().Name} cannot tell which thread the world runs on.");
}
