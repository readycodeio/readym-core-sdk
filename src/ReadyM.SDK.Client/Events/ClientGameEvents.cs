using ReadyM.Api.ECS.Worlds;
using ReadyM.SDK.Events;

namespace ReadyM.SDK.Client.Events;

/// <summary>Raises an event locally or sends it to the server according to its declaration.</summary>
internal sealed class ClientGameEvents(GameEventRoutes routes, ArchetypeRegistry archetypes)
#pragma warning disable CS0618 // A mod may still ask for them by the former names
    : IClientGameEvents, IClientNetworkedEvents
#pragma warning restore CS0618
{
    /// <summary>Set from the client's update, so a prediction can time out while nothing answers it.</summary>
    public double Now { get; set; }

    public INetworkedEventRaise Raise<T>(T networkEvent) where T : struct, IGameEvent
    {
        if (!archetypes.IsOnOwnThread)
            throw new EventRaisedOffEcsThreadException(typeof(T));

        return ((IClientGameEventCoordinator<T>)routes.For<T>()).Raise(networkEvent, Now);
    }

    void IGameEvents.Raise<T>(T networkEvent) => Raise(networkEvent);
}
