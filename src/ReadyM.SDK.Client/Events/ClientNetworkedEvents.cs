using LiteNetLib;
using Microsoft.Extensions.Logging;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Multiplayer.Client;
using ReadyM.Api.Multiplayer.ECS.Managers;
using ReadyM.Api.Multiplayer.Interning;
using ReadyM.Api.Multiplayer.Protocol.Enums;
using ReadyM.Api.Multiplayer.RPC;
using ReadyM.Api.Multiplayer.Serialization;
using ReadyM.SDK.Events;

namespace ReadyM.SDK.Client.Events;

/// <summary>Sends raised events to the server, which runs their stages and answers.</summary>
internal sealed class ClientNetworkedEvents(
    IRpcClient relay, PredictedRaiseRegistry predictedRaises, ArchetypeRegistry archetypes, IInternedStringIndex internedStrings,
    INetworkedEntityManager entities, ILogger logger, IEnumerable<INetworkedEventContract> contracts, RpcContractRegistry rpcContracts)
    : IClientNetworkedEvents
{
    // Each declared event's code on the wire, by its type
    private readonly Dictionary<Type, RelayMessageCode> _codes = contracts.ToDictionary(
        contract => contract.EventType,
        contract => contract.CodeInSet + rpcContracts.GetOffset(RpcContractKind.NetworkedEvent, contract.ContractSet));

    /// <summary>Set from the client's update, so a prediction can time out while nothing answers it.</summary>
    public double Now { get; set; }

    public INetworkedEventRaise Raise<T>(T networkEvent) where T : struct, INetworkedEvent
    {
        if (!archetypes.IsOnOwnThread)
            throw new EventRaisedOffEcsThreadException(typeof(T));

        if (!_codes.TryGetValue(typeof(T), out var code))
            throw new InvalidOperationException($"{typeof(T).Name} is not a networked event any walked assembly declares.");

        var message = RelayMessage.ToServer(code, DeliveryMethod.ReliableOrdered);
        networkEvent.WriteNetwork(
            message.Writer, new NetworkSerializationContext(internedStrings, entities, logger, typeof(T).Name));
        relay.SendMessage(message);

        return predictedRaises.StartRaise(code, Now);
    }

    void INetworkedEvents.Raise<T>(T networkEvent) => Raise(networkEvent);
}
