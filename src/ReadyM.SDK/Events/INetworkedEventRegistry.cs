using ReadyM.Api.Multiplayer.RPC;

namespace ReadyM.SDK.Events;

internal interface INetworkedEventRegistry
{
    // NOTE: Visitor pattern to handle generics without reflection.
    void Accept(INetworkedEventRegistryCallback callback);

    INetworkedEventRegistry RegisterEvent<T>(INetworkedEventContract<T> contract) where T : struct, INetworkedEvent;

    INetworkedEventRegistry RegisterHandlers<T>(RpcSide side, INetworkedEventHandlers<T> handlers) where T : struct, INetworkedEvent;
}
