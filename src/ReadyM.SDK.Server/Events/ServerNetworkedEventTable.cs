using ReadyM.Api.DI;
using ReadyM.Api.Multiplayer.RPC;
using ReadyM.Relay.Server.Sdk.Rpc;
using ReadyM.SDK.Events;

namespace ReadyM.SDK.Server.Events;

// Built, started and disposed on the thread that starts and stops the host; a raise reads it from the world thread
internal sealed class ServerNetworkedEventTable : INetworkedEventTable, IHostedService
{
    private readonly RpcApi _relay;
    private readonly INetworkedEventEntityReader _entities;
    private readonly ServerNetworkedEventPolicy _policy;
    private readonly ServerNetworkedEventScopes _scopes;
    private readonly ServerNetworkedEventSender _sender;

    private readonly Dictionary<Type, INetworkedEventCoordinator> _coordinators = [];

    // Each event's handler sets, a List<INetworkedEventHandlers<T>> by T, all taken in before the first contract
    private readonly Dictionary<Type, object> _handlers = [];

    // An event declared by two copies of one assembly gets one coordinator, for the copy this side's handlers name
    private readonly Dictionary<string, Type> _declared = [];

    public ServerNetworkedEventTable(
        IEnumerable<INetworkedEventRegistration> registrations,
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

        var all = registrations.ToList();

        foreach (var registration in all)
            if (registration.Side == RpcSide.Server)
                registration.Register(this);

        foreach (var registration in all)
            if (registration.Side is null)
                registration.Register(this);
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

    void INetworkedEventTable.Declare<T>(INetworkedEventContract<T> contract)
    {
        var identity = typeof(T).FullName + ", " + typeof(T).Assembly.GetName().Name;

        if (_declared.TryGetValue(identity, out var declared))
        {
            if (declared == typeof(T) || _handlers.ContainsKey(declared) || !_handlers.ContainsKey(typeof(T)))
                return;

            _coordinators.Remove(declared);
        }

        _declared[identity] = typeof(T);
        _coordinators[typeof(T)] = new ServerNetworkedEventCoordinator<T>(
            contract, HandlersOf<T>(), _relay, _entities, _policy, _scopes, _sender);
    }

    void INetworkedEventTable.AddHandlers<T>(INetworkedEventHandlers<T> handlers)
    {
        if (!_handlers.TryGetValue(typeof(T), out var sets))
            _handlers[typeof(T)] = sets = new List<INetworkedEventHandlers<T>>();

        ((List<INetworkedEventHandlers<T>>)sets).Add(handlers);
    }

    private List<INetworkedEventHandlers<T>> HandlersOf<T>() where T : struct, INetworkedEvent
        => _handlers.TryGetValue(typeof(T), out var sets) ? (List<INetworkedEventHandlers<T>>)sets : [];
}
