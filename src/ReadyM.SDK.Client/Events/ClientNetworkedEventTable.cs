using Friflo.Engine.ECS;
using ReadyM.Api.DI;
using ReadyM.Api.Helpers;
using ReadyM.Api.Multiplayer.Client;
using ReadyM.Api.Multiplayer.RPC;
using ReadyM.SDK.Events;

namespace ReadyM.SDK.Client.Events;

// The client's table, apart from ClientNetworkedEvents: a mod's handlers often raise events, so they take
// INetworkedEvents, and the raiser taking the handler sets would be a dependency cycle
// Built, started and disposed on the thread that starts and stops the game's mods
internal sealed class ClientNetworkedEventTable : INetworkedEventTable, IHostedService
{
    private readonly IRpcClient _relay;
    private readonly INetworkedEventEntityReader _entities;
    private readonly PredictedRaiseRegistry _predictedRaises;
    private readonly PendingActionScheduler<CommandBufferSynced> _ecsScheduler;

    private readonly Dictionary<Type, INetworkedEventCoordinator> _coordinators = [];

    // Each event's handler sets, a List<INetworkedEventHandlers<T>> by T, all taken in before the first contract
    private readonly Dictionary<Type, object> _handlers = [];

    // An event declared by two copies of one assembly gets one coordinator, for the copy this side's handlers name
    private readonly Dictionary<string, Type> _declared = [];

    public ClientNetworkedEventTable(
        IEnumerable<INetworkedEventRegistration> registrations,
        IRpcClient relay,
        INetworkedEventEntityReader entities,
        PredictedRaiseRegistry predictedRaises,
        PendingActionScheduler<CommandBufferSynced> ecsScheduler)
    {
        _relay = relay;
        _entities = entities;
        _predictedRaises = predictedRaises;
        _ecsScheduler = ecsScheduler;

        var all = registrations.ToList();

        foreach (var registration in all)
            if (registration.Side == RpcSide.Client)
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
        _coordinators[typeof(T)] = new ClientNetworkedEventCoordinator<T>(
            contract, HandlersOf<T>(), _relay, _entities, _predictedRaises, _ecsScheduler);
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
