using ReadyM.Api.Multiplayer.RPC;
using ReadyM.SDK.Events;

namespace ReadyM.SDK.Client.Events;

internal sealed class ClientNetworkedEventRegistry(IEnumerable<INetworkedEventRegistration> registrations)
    : NetworkedEventRegistryBase(registrations, RpcSide.Client);
