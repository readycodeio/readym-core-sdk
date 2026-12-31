using System.ComponentModel;

namespace ReadyM.Api.Multiplayer.RPC;

/// <exclude />
/// <summary>
/// The contract sets one assembly declares, implemented by generated code. The contract registry runs every registration
/// as it is built.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IRpcContractRegistration
{
    void Register(IRpcContractRegistry registry);
}
