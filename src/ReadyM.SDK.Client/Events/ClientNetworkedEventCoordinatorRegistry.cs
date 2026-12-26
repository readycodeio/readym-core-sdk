using Friflo.Engine.ECS;
using ReadyM.Api.DI;
using ReadyM.Api.Helpers;
using ReadyM.Api.Multiplayer.Client;
using ReadyM.SDK.Events;

namespace ReadyM.SDK.Client.Events;

// Apart from ClientNetworkedEvents: a mod's handlers often raise events, so they take INetworkedEvents, and the raiser
// taking the handler sets would be a dependency cycle
// Built, started and disposed on the thread that starts and stops the game's mods
internal sealed class ClientNetworkedEventCoordinatorRegistry : INetworkedEventRegistryCallback, IHostedService
{
    private readonly IRpcClient _relay;
    private readonly INetworkedEventEntityReader _entities;
    private readonly PredictedRaiseRegistry _predictedRaises;
    private readonly PendingActionScheduler<CommandBufferSynced> _ecsScheduler;

    private readonly Dictionary<Type, INetworkedEventCoordinator> _coordinators = [];

    public ClientNetworkedEventCoordinatorRegistry(
        INetworkedEventRegistry events,
        IRpcClient relay,
        INetworkedEventEntityReader entities,
        PredictedRaiseRegistry predictedRaises,
        PendingActionScheduler<CommandBufferSynced> ecsScheduler)
    {
        _relay = relay;
        _entities = entities;
        _predictedRaises = predictedRaises;
        _ecsScheduler = ecsScheduler;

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

    void INetworkedEventRegistryCallback.AcceptEvent<T>(INetworkedEventContract<T> contract, IReadOnlyList<INetworkedEventHandlers<T>> handlers)
        => _coordinators.Add(typeof(T), new ClientNetworkedEventCoordinator<T>(
            contract, handlers, _relay, _entities, _predictedRaises, _ecsScheduler));
}
