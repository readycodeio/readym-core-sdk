using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;
using ReadyM.Api.Multiplayer.Protocol.Enums;
using ReadyM.Relay.Server.Sdk.Rpc;
using ReadyM.SDK.Events;
using ReadyM.SDK.Events.Registry;

namespace ReadyM.SDK.Server.Events;

// Built, started and disposed on the thread that starts and stops the host; a raise reads it from the world thread
internal sealed class ServerNetworkedEventSynchronizer : IHostedService
{
    private class RegisterCoordinatorCallback(ServerNetworkedEventSynchronizer owner) : INetworkedEventRegistryCallback
    {
        public void AcceptEvent<T>(INetworkedEventRegistry registry, INetworkedEventContract<T> contract)
            where T : struct, INetworkedEvent
        {
            owner._logger.LogTrace("Registering server coordinator for: {EventType} with code {Code}", typeof(T).Name, contract.Code);
            owner._coordinators.Add(typeof(T), new ServerNetworkedEventCoordinator<T>(
                contract, owner._handlerRegistry.GetHandlers<T>(), owner._relay, owner._entities, owner._policy, owner._scopes, owner._sender));
        }

        public void AcceptModEvent(INetworkedEventRegistry registry, RelayMessageCode code, string name)
            => throw new NotSupportedException($"The managed mod side registers events by their type, so {name} cannot arrive as a mod event here.");
    }

    private readonly NetworkedEventHandlerRegistry _handlerRegistry;
    private readonly RpcApi _relay;
    private readonly INetworkedEventEntityReader _entities;
    private readonly ServerNetworkedEventPolicy _policy;
    private readonly ServerNetworkedEventScopes _scopes;
    private readonly ServerNetworkedEventSender _sender;
    private readonly ILogger _logger;

    private readonly Dictionary<Type, IHostedService> _coordinators = [];

    public ServerNetworkedEventSynchronizer(
        INetworkedEventRegistry eventRegistry,
        NetworkedEventHandlerRegistry handlerRegistry,
        RpcApi relay,
        INetworkedEventEntityReader entities,
        ServerNetworkedEventPolicy policy,
        ServerNetworkedEventScopes scopes,
        ServerNetworkedEventSender sender,
        ILogger logger)
    {
        _handlerRegistry = handlerRegistry;
        _relay = relay;
        _entities = entities;
        _policy = policy;
        _scopes = scopes;
        _sender = sender;
        _logger = logger;

        // Not in OnScopeStart: a mod's Init and the services started before this one raise events too
        eventRegistry.Accept(new RegisterCoordinatorCallback(this));
    }

    public ServerNetworkedEventCoordinator<T> GetCoordinator<T>()
        where T : struct, INetworkedEvent
        => _coordinators.TryGetValue(typeof(T), out var coordinator)
            ? (ServerNetworkedEventCoordinator<T>)coordinator
            : throw new InvalidOperationException($"{typeof(T).Name} is not a networked event any walked assembly declares.");

    public void OnScopeStart()
    {
        foreach (var coordinator in _coordinators.Values)
        {
            coordinator.OnScopeStart();
        }
    }

    public void Dispose()
    {
        foreach (var coordinator in _coordinators.Values)
        {
            coordinator.Dispose();
        }
    }
}
