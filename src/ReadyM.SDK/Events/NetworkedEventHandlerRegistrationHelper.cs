using System.ComponentModel;
using ReadyM.Api.DI;
using ReadyM.Api.Multiplayer.ECS.Registry;
using ReadyM.Api.Multiplayer.RPC;
using ReadyM.SDK.Events.Registry;

namespace ReadyM.SDK.Events;

/// <summary>
/// Registers one mod's handlers for a networked event, on one side. Public and stateless: generated code in any mod
/// assembly calls it, and the registration interfaces are internal to the SDK.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class NetworkedEventHandlerRegistrationHelper
{
    public static void Register<THandlers, T>(IDependencyContainer services, RpcSide side)
        where THandlers : class, INetworkedEventHandlers<T>
        where T : struct, INetworkedEvent
    {
        services.RegisterSingleton<THandlers>();

        switch (side)
        {
            case RpcSide.Server:
                services.RegisterSingleton<INetworkedEventHandlerRegistration, ServerNetworkedEventHandlerRegistration<THandlers, T>>();
                break;
            case RpcSide.Client:
                services.RegisterSingleton<INetworkedEventHandlerRegistration, ClientNetworkedEventHandlerRegistration<THandlers, T>>();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(side), side, "Unhandled RPC side.");
        }
    }

    private sealed class ServerNetworkedEventHandlerRegistration<THandlers, T>(ServerSideSettings serverSide, THandlers handlers) : INetworkedEventHandlerRegistration
        where THandlers : class, INetworkedEventHandlers<T>
        where T : struct, INetworkedEvent
    {
        public void Register(NetworkedEventHandlerRegistry registry)
        {
            if (serverSide.IsServerSide)
            {
                registry.RegisterHandlers<T>(handlers);
            }
        }
    }

    private sealed class ClientNetworkedEventHandlerRegistration<THandlers, T>(ServerSideSettings serverSide, THandlers handlers) : INetworkedEventHandlerRegistration
        where THandlers : class, INetworkedEventHandlers<T>
        where T : struct, INetworkedEvent
    {
        public void Register(NetworkedEventHandlerRegistry registry)
        {
            if (!serverSide.IsServerSide)
            {
                registry.RegisterHandlers<T>(handlers);
            }
        }
    }
}
