using System.ComponentModel;
using ReadyM.Api.DI;
using ReadyM.Api.Multiplayer.Serialization;

namespace ReadyM.Relay.Server.Sdk.Rpc;

/// <exclude />
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class ServerRpcHandlersBase : IHostedService
{
    public RpcApi Rpc { protected get; set; }
    public IRelaySerializer Serializer { protected get; set; }

    /// <summary>
    /// Where entity parameters are looked up when a message arrives, set by the host. A ReadyM.SDK type this assembly
    /// cannot name, so it is held as an object.
    /// </summary>
    internal object? RpcEntities { get; set; }

    protected abstract void InitRpc();
    protected abstract void DeInitRpc();

    private bool _handlersAdded;

    public void OnScopeStart()
    {
        InitRpc();
        _handlersAdded = true;
    }

    // A container disposes a service once per registration that owns it, so a mod that registers this instance again
    // under an interface gets here twice. The relay refuses to remove a handler it does not have.
    public virtual void Dispose()
    {
        if (_handlersAdded)
        {
            _handlersAdded = false;
            DeInitRpc();
        }

        GC.SuppressFinalize(this);
    }
}