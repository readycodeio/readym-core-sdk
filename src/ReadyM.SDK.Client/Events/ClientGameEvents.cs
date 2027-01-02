using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.Client;
using ReadyM.Api.ECS.Worlds;
using ReadyM.SDK.Events;

namespace ReadyM.SDK.Client.Events;

/// <summary>Raises an event locally or sends it to the server according to its declaration.</summary>
internal sealed class ClientGameEvents(GameEventRegistry registry, ArchetypeRegistry archetypes, IRpcClient relay, PredictedRaiseRegistry predictions)
#pragma warning disable CS0618 // A mod may still ask for them by the former names
    : IClientGameEvents, IClientNetworkedEvents, INetworkedEventRaise
#pragma warning restore CS0618
{
    /// <summary>Set from the client's update, so a prediction can time out while nothing answers it.</summary>
    public double Now { get; set; }

    public INetworkedEventRaise Raise<T>(T gameEvent) where T : struct, IGameEvent
    {
        if (!archetypes.IsOnOwnThread)
            throw new EventRaisedOffEcsThreadException(typeof(T));

        var access = registry.Access<T>();
        if (access.Contract is { } contract)
        {
            access.EnqueueSend(gameEvent, relay);
            return predictions.StartRaise(contract.Code, Now);
        }

        access.Enqueue(gameEvent, new EventContext(relay.PlayerId ?? PlayerId.Invalid, true, new EventCancellation(), DimensionId.Invalid));
        return this;
    }

    INetworkedEventRaise INetworkedEventRaise.Predicting(Action prediction)
        => throw new InvalidOperationException("Local events cannot be predicted.");

    INetworkedEventRaise INetworkedEventRaise.Rollback(Action rollback)
        => throw new InvalidOperationException("Local events cannot be rolled back.");

    void IGameEvents.Raise<T>(T gameEvent) => Raise(gameEvent);
}
