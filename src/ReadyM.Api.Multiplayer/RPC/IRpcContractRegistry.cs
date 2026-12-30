using System.ComponentModel;

namespace ReadyM.Api.Multiplayer.RPC;

/// <exclude />
/// <summary>
/// The contract registry as a registration sees it. No code is handed out while it runs, so there is none to read. Each set
/// comes with the names of its messages, in the order its codes number them.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IRpcContractRegistry
{
    void RegisterServerRpcs(string id, params string[] codeNames);

    void RegisterNetworkedEvents(string id, params string[] codeNames);

    void RegisterBetweenClientsRpcs(string id, params string[] codeNames);
}

/// <summary>What a set's messages are, in the order the codes are handed out.</summary>
internal enum RpcContractKind
{
    ServerRpc,
    NetworkedEvent,
    BetweenClientsRpc,
}
