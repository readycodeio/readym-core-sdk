using ReadyM.Api.DI;
using ReadyM.SDK.Events;

namespace ReadyM.SDK.Server.Events;

/// <summary>Registers the server's coordinator for each declared event, handled here or not.</summary>
internal sealed class ServerNetworkedEventCoordinatorRegistration : INetworkedEventCoordinatorRegistration
{
    public void RegisterLocal<T>(IDependencyContainer container) where T : struct, IGameEvent
        => container.RegisterSingleton<IGameEventCoordinator, ServerLocalEventCoordinator<T>>();

    public void Register<T>(IDependencyContainer container, INetworkedEventContract<T> contract)
        where T : struct, INetworkedEvent
    {
        container.RegisterSingleton(contract);
        container.RegisterSingleton<ServerNetworkedEventCoordinator<T>>();

        // The mapping resolves to the coordinator's own singleton: one instance is the hosted service and the table's entry
        container.RegisterMapping<IGameEventCoordinator, ServerNetworkedEventCoordinator<T>>();
    }
}
