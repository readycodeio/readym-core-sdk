using ReadyM.Api.DI;
using ReadyM.Relay.Server.Sdk.Rpc;
using ReadyM.SDK.Events;

namespace ReadyM.SDK.Server.Events;

// Built, started and disposed on the thread that starts and stops the host; a raise reads it from the world thread
internal sealed class ServerNetworkedEventCoordinatorRegistry : INetworkedEventRegistryCallback, IHostedService
{
    private readonly RpcApi _relay;
    private readonly INetworkedEventEntityReader _entities;
    private readonly ServerNetworkedEventPolicy _policy;
    private readonly ServerNetworkedEventScopes _scopes;
    private readonly ServerNetworkedEventSender _sender;

    private readonly Dictionary<Type, INetworkedEventCoordinator> _coordinators = [];

    public ServerNetworkedEventCoordinatorRegistry(
        INetworkedEventRegistry events,
        RpcApi relay,
        INetworkedEventEntityReader entities,
        ServerNetworkedEventPolicy policy,
        ServerNetworkedEventScopes scopes,
        ServerNetworkedEventSender sender)
    {
        _relay = relay;
        _entities = entities;
        _policy = policy;
        _scopes = scopes;
        _sender = sender;

        events.Accept(this);
    }

    public void OnScopeStart()
    {
        foreach (var coordinator in _coordinators.Values)
            coordinator.Subscribe();
    }

    public void Dispose()
    {
        foreach (var coordinator in _coordinators.Values)
            coordinator.Dispose();
    }

    // The event's coordinator; an event no walked assembly declares throws, naming it
    public ServerNetworkedEventCoordinator<T> Coordinator<T>() where T : struct, INetworkedEvent
        => _coordinators.TryGetValue(typeof(T), out var coordinator)
            ? (ServerNetworkedEventCoordinator<T>)coordinator
            : throw new InvalidOperationException($"{typeof(T).Name} is not a networked event any walked assembly declares.");

    void INetworkedEventRegistryCallback.AcceptEvent<T>(INetworkedEventContract<T> contract, IReadOnlyList<INetworkedEventHandlers<T>> handlers)
        => _coordinators.Add(typeof(T), new ServerNetworkedEventCoordinator<T>(
            contract, handlers, _relay, _entities, _policy, _scopes, _sender));
}
