using ReadyM.Api.Multiplayer.Protocol.Enums;

namespace ReadyM.SDK.Events.Registry;

internal interface INetworkedEventRegistryCallback
{
    void AcceptEvent<T>(INetworkedEventRegistry registry, INetworkedEventContract<T> contract)
        where T : struct, INetworkedEvent;

    void AcceptModEvent(INetworkedEventRegistry registry, RelayMessageCode code, string name);
}
