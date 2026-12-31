using LiteNetLib;
using Microsoft.Extensions.Logging;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Multiplayer.Client;
using ReadyM.Api.Multiplayer.ECS.Managers;
using ReadyM.Api.Multiplayer.Interning;
using ReadyM.Api.Multiplayer.Serialization;
using ReadyM.SDK.Events;

namespace ReadyM.SDK.Client.Events;

/// <summary>Sends raised events to the server, which runs their stages and answers.</summary>
internal sealed class ClientGameEvents(
    IRpcClient relay, PredictedRaiseRegistry predictedRaises, ArchetypeRegistry archetypes, IInternedStringIndex internedStrings,
    INetworkedEntityManager entities, ILogger logger)
#pragma warning disable CS0618 // A mod may still ask for them by the former names
    : IClientGameEvents, IClientNetworkedEvents
#pragma warning restore CS0618
{
    /// <summary>Set from the client's update, so a prediction can time out while nothing answers it.</summary>
    public double Now { get; set; }

    public INetworkedEventRaise Raise<T>(T networkEvent) where T : struct, INetworkedEvent
    {
        if (!archetypes.IsOnOwnThread)
            throw new EventRaisedOffEcsThreadException(typeof(T));

        var message = RelayMessage.ToServer(networkEvent.Code, DeliveryMethod.ReliableOrdered);
        networkEvent.WriteNetwork(
            message.Writer, new NetworkSerializationContext(internedStrings, entities, logger, typeof(T).Name));
        relay.SendMessage(message);

        return predictedRaises.StartRaise(networkEvent.Code, Now);
    }

    void IGameEvents.Raise<T>(T networkEvent) => Raise(networkEvent);
}
