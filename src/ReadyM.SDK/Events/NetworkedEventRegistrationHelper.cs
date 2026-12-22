using System.ComponentModel;
using ReadyM.Api.DI;
using ReadyM.Api.Multiplayer.RPC;

namespace ReadyM.SDK.Events;

/// <summary>
/// Registers one networked event, or one mod's handlers for it, as ComponentRegistrationHelper registers a component.
/// Public and stateless: generated code in any mod assembly calls it, and the registration interfaces are internal to
/// the SDK.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class NetworkedEventRegistrationHelper
{
    /// <summary>Declares an event, from the assembly that declares it.</summary>
    public static void Register<T>(IDependencyContainer services, INetworkedEventContract<T> contract)
        where T : struct, INetworkedEvent
        => services.RegisterSingleton<INetworkedEventRegistration>(new ContractRegistration<T>(contract));

    /// <summary>Adds one mod's handlers for an event, on one side.</summary>
    public static void RegisterHandlers<THandlers, T>(IDependencyContainer services, RpcSide side)
        where THandlers : class, INetworkedEventHandlers<T>
        where T : struct, INetworkedEvent
    {
        services.RegisterSingleton<THandlers>();

        // A type, not an instance: the container builds it with the handlers, which take services, when it builds the
        // side's table
        switch (side)
        {
            case RpcSide.Server:
                Map<ServerHandlersRegistration<THandlers, T>>(services);
                break;
            case RpcSide.Client:
                Map<ClientHandlersRegistration<THandlers, T>>(services);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(side), side, "Unhandled RPC side.");
        }
    }

    private static void Map<TRegistration>(IDependencyContainer services)
        where TRegistration : class, INetworkedEventRegistration
    {
        services.RegisterSingleton<TRegistration>();
        services.RegisterMapping<INetworkedEventRegistration, TRegistration>();
    }

    private sealed class ContractRegistration<T>(INetworkedEventContract<T> contract) : INetworkedEventRegistration
        where T : struct, INetworkedEvent
    {
        public RpcSide? Side => null;

        public void Register(INetworkedEventTable table) => table.Declare(contract);
    }

    private sealed class ServerHandlersRegistration<THandlers, T>(THandlers handlers) : INetworkedEventRegistration
        where THandlers : class, INetworkedEventHandlers<T>
        where T : struct, INetworkedEvent
    {
        public RpcSide? Side => RpcSide.Server;

        public void Register(INetworkedEventTable table) => table.AddHandlers<T>(handlers);
    }

    private sealed class ClientHandlersRegistration<THandlers, T>(THandlers handlers) : INetworkedEventRegistration
        where THandlers : class, INetworkedEventHandlers<T>
        where T : struct, INetworkedEvent
    {
        public RpcSide? Side => RpcSide.Client;

        public void Register(INetworkedEventTable table) => table.AddHandlers<T>(handlers);
    }
}
