using Friflo.Engine.ECS;
using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;
using ReadyM.Api.Helpers;
using ReadyM.Api.Multiplayer.Client;
using ReadyM.Api.Multiplayer.Protocol.Enums;
using ReadyM.SDK.Events;
using ReadyM.SDK.Events.Registry;

namespace ReadyM.SDK.Client.Events;

// Apart from ClientNetworkedEvents: a mod's handlers often raise events, so they take INetworkedEvents, and the raiser
// taking the handlers would be a dependency cycle
internal sealed class ClientNetworkedEventSynchronizer : IHostedService
{
    private class RegisterCoordinatorCallback(ClientNetworkedEventSynchronizer owner) : INetworkedEventRegistryCallback
    {
        public void AcceptEvent<T>(INetworkedEventRegistry registry, INetworkedEventContract<T> contract)
            where T : struct, INetworkedEvent
        {
            owner._logger.LogTrace("Registering client coordinator for: {EventType} with code {Code}", typeof(T).Name, contract.Code);
            owner._coordinators.Add(new ClientNetworkedEventCoordinator<T>(
                contract, owner._handlerRegistry.GetHandlers<T>(), owner._relayClient, owner._entities, owner._predictedRaiseRegistry, owner._ecsScheduler));
        }

        public void AcceptModEvent(INetworkedEventRegistry registry, RelayMessageCode code, string name)
            => throw new NotSupportedException($"The client registers events by their type, so {name} cannot arrive as a mod event here.");
    }

    private readonly INetworkedEventRegistry _eventRegistry;
    private readonly NetworkedEventHandlerRegistry _handlerRegistry;
    private readonly IRpcClient _relayClient;
    private readonly INetworkedEventEntityReader _entities;
    private readonly PredictedRaiseRegistry _predictedRaiseRegistry;
    private readonly PendingActionScheduler<CommandBufferSynced> _ecsScheduler;
    private readonly ILogger _logger;

    private readonly List<IHostedService> _coordinators = [];

    public ClientNetworkedEventSynchronizer(
        INetworkedEventRegistry eventRegistry,
        NetworkedEventHandlerRegistry handlerRegistry,
        IRpcClient relayClient,
        INetworkedEventEntityReader entities,
        PredictedRaiseRegistry predictedRaiseRegistry,
        PendingActionScheduler<CommandBufferSynced> ecsScheduler,
        ILogger logger)
    {
        _eventRegistry = eventRegistry;
        _handlerRegistry = handlerRegistry;
        _relayClient = relayClient;
        _entities = entities;
        _predictedRaiseRegistry = predictedRaiseRegistry;
        _ecsScheduler = ecsScheduler;
        _logger = logger;
    }

    public void OnScopeStart()
    {
        _eventRegistry.Accept(new RegisterCoordinatorCallback(this));

        foreach (var coordinator in _coordinators)
        {
            coordinator.OnScopeStart();
        }
    }

    public void Dispose()
    {
        foreach (var coordinator in _coordinators)
        {
            coordinator.Dispose();
        }
    }
}
