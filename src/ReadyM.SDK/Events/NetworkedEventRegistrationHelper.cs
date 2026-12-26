using System.ComponentModel;
using ReadyM.Api.DI;
using ReadyM.SDK.Events.Registry;

namespace ReadyM.SDK.Events;

/// <summary>
/// Registers one networked event, from the assembly that declares it. Public and stateless: generated code in any mod
/// assembly calls it, and the registration interfaces are internal to the SDK.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class NetworkedEventRegistrationHelper
{
    public static void Register<T>(IDependencyContainer services, INetworkedEventContract<T> contract)
        where T : struct, INetworkedEvent
        => services.RegisterSingleton<INetworkedEventRegistration>(new NetworkedEventRegistration<T>(contract));

    private sealed class NetworkedEventRegistration<T>(INetworkedEventContract<T> contract) : INetworkedEventRegistration
        where T : struct, INetworkedEvent
    {
        public void Register(INetworkedEventRegistry registry) => registry.RegisterEvent(contract);
    }
}
