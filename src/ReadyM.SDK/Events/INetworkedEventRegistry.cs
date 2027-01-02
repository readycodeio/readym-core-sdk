using System.ComponentModel;
using ReadyM.Api.Multiplayer.RPC;

namespace ReadyM.SDK.Events;

/// <exclude />
/// <summary>Where generated code declares an assembly's game events and handlers.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface INetworkedEventRegistry
{
    /// <summary>Declares a local event without a wire contract.</summary>
    void DeclareLocal<T>() where T : struct, IGameEvent;

    /// <summary>Declares a replicated event with its wire contract.</summary>
    void Declare<T>(INetworkedEventContract<T> contract) where T : struct, INetworkedEvent;

    /// <summary>Adds one mod's handlers for an event, on one side.</summary>
    void AddHandlers<THandlers, T>(RpcSide side)
        where THandlers : class, IGameEventHandlers<T>
        where T : struct, IGameEvent;
}
