using System.ComponentModel;
using DryIoc;
using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;
using ReadyM.Api.Multiplayer.ECS.Managers;
using ReadyM.Api.Multiplayer.Interning;
using ReadyM.Api.Multiplayer.RPC;
using ReadyM.Api.Multiplayer.Serialization;
using ReadyM.SDK.Entities;

namespace ReadyM.Relay.Server.Sdk.Rpc;

/// <exclude />
/// <remarks>
/// DI hands a handler class out with Rpc, SerializationContext, Entities, Logger and its codes' offset set by LateBind; they
/// are not set inside the class's own constructor, and a class built with new has none of them.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class ServerRpcHandlersBase : IHostedService
{
    protected RpcApi Rpc { get; private set; } = null!;

    /// <summary>What RPC parameters are written and read with.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    protected NetworkSerializationContext SerializationContext;

    /// <summary>What the codes of the class's contract set are moved by on the wire.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    protected ushort ServerRpcOffset { get; private set; }

    /// <summary>Where entity parameters are looked up when a message arrives.</summary>
    internal IEntityApi Entities { get; private set; } = null!;

    /// <summary>Where a skipped entity parameter and a handler that threw are reported.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    protected internal ILogger Logger { get; private set; } = null!;

    /// <summary>Hands the class what its author left out of its constructor, right after DI built it.</summary>
    internal void LateBind(
        RpcApi rpc,
        IInternedStringIndex internedStrings,
        INetworkedEntityManager networkedEntities,
        IEntityApi entities,
        ILogger logger,
        RpcContractRegistry rpcContracts,
        string contractSet)
    {
        Rpc = rpc;
        SerializationContext = new NetworkSerializationContext(internedStrings, networkedEntities, logger, GetType().Name);
        Entities = entities;
        Logger = logger;
        ServerRpcOffset = rpcContracts.GetOffset(RpcContractKind.ServerRpc, contractSet);
    }

    /// <summary>Registers a handler class as a singleton DI builds and late-binds before handing it out.</summary>
    /// <param name="contractSet">The Id of the contract set the class implements, from its generated manifest.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void Register<THandlers>(IDependencyContainer services, string contractSet) where THandlers : ServerRpcHandlersBase
        => services.RegisterLateBound<THandlers>((handlers, r) => handlers.LateBind(
            r.Resolve<RpcApi>(), r.Resolve<IInternedStringIndex>(),
            r.Resolve<INetworkedEntityManager>(), r.Resolve<IEntityApi>(), r.Resolve<ILogger>(),
            r.Resolve<RpcContractRegistry>(), contractSet));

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