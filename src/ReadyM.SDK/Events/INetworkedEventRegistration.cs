using ReadyM.Api.Multiplayer.RPC;

namespace ReadyM.SDK.Events;

internal interface INetworkedEventRegistration
{
    // Null for a contract, which every side declares
    RpcSide? Side { get; }

    void Register(INetworkedEventTable table);
}
