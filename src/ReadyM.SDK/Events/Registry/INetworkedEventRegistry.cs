using ReadyM.Api.Multiplayer.Protocol.Enums;

namespace ReadyM.SDK.Events.Registry;

internal interface INetworkedEventRegistry
{
    // NOTE: Visitor pattern to handle generics without reflection.
    void Accept(INetworkedEventRegistryCallback callback);

    INetworkedEventRegistry RegisterEvent<T>(INetworkedEventContract<T> contract)
        where T : struct, INetworkedEvent;

    // An event a mod declares, on the AOT side: it has no managed type there, so its code and name are all it has
    INetworkedEventRegistry RegisterModEvent(RelayMessageCode code, string name);
}
