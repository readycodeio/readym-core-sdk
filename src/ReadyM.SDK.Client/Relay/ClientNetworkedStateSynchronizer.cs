using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using LiteNetLib;
using LiteNetLib.Utils;
using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;
using ReadyM.Api.ECS.Systems;
using ReadyM.Api.Idents;
using ReadyM.Api.Mapping.Tags;
using ReadyM.Api.Multiplayer.Client;
using ReadyM.Api.Multiplayer.ECS;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.ECS.Jobs;
using ReadyM.Api.Multiplayer.ECS.Managers;
using ReadyM.Api.Multiplayer.ECS.Registry;
using ReadyM.Api.Multiplayer.ECS.Systems;
using ReadyM.Api.Multiplayer.ECS.Values;
using ReadyM.Api.Multiplayer.Extensions;
using ReadyM.Api.Multiplayer.Interning;
using ReadyM.Api.Multiplayer.Protocol;
using ReadyM.Api.Multiplayer.Protocol.Enums;
using ReadyM.SDK.Client.Relay.Accounting;
using ReadyM.SDK.Client.Relay.ConflictResolution;
using ReadyM.SDK.Client.Relay.ECS.Systems;
using ReadyM.SDK.Client.Relay.State;

namespace ReadyM.SDK.Client.Relay;

internal class ClientNetworkedStateSynchronizer : IHostedService
{
    private class RegisterSystemCallback(ClientNetworkedStateSynchronizer owner) : INetworkedComponentRegistryCallback
    {
        public void AcceptModComponent(INetworkedComponentRegistry registry, ModComponentInfo info, string typeFullName)
            => throw new NotSupportedException(
                $"{nameof(AcceptModComponent)} is not supported here: the client does not load server mods, so it never sees a mod component. "
                + $"Offending component: {typeFullName}.");

        public void AcceptComponent<T>(INetworkedComponentRegistry registry, T defaultValue = default)
            where T : struct, INetworkedComponent
        {
            var id = registry.GetNetworkedComponentId<T>();
            var deliveryMethod = registry.GetNetworkedComponentDeliveryMethod<T>();

            if (!typeof(IServerAuthoritative).IsAssignableFrom(typeof(T)))
            {
                owner.Logger.LogTrace("Registering client send for: {ComponentType} with ID {Id}", typeof(T).Name, id);
                owner.SendSystemGroup.Add(new ClientSendComponentDeltaSystem<T>(
                    id, owner._netTime, deliveryMethod, owner.RelayClient, owner._predictionHooks.For<T>(), owner._internedStrings,
                    owner.NetEntity, owner.Logger));
            }

            owner._clearDirtySystemGroup.Add(new ClearDirtySystem<T>());
        }
    }

    protected readonly ClientState State;
    protected readonly INetworkedEntityManager NetEntity;
    protected readonly IRelayClient RelayClient;
    protected readonly ILogger Logger;

    private readonly IClientNetworkTime _netTime;
    private readonly PredictionDeltaHooks _predictionHooks;
    private readonly ClientInternedStringIndex _internedStrings;
    protected readonly NetworkedComponentJobRegistry NetworkedComponentJobRegistry;
    private readonly ClientEcsUpdateLoop _ecsLoop;
    private readonly ClientOwnershipManager _ownershipManager;
    private readonly ReceiveSystem _receiveSystem;
    private readonly INetworkedComponentRegistry _netComponentRegistry;

    private readonly SystemGroup _clearDirtySystemGroup;

    /// <summary>
    /// The client's ledger: which scopes the server lets the local player see, and which of its own creates and deletes
    /// still have to be sent.
    /// </summary>
    internal ClientLedger Ledger { get; }

    protected SystemGroup ReceiveSystemGroup { get; }

    protected SystemGroup SendSystemGroup { get; }

    protected SystemGroup SyncSystemGroup { get; }

    public ClientNetworkedStateSynchronizer(INetworkedEntityManager netEntity,
        IClientNetworkTime netTime,
        ClientState state,
        NetworkedComponentJobRegistry netJobRegistry,
        INetworkedComponentRegistry netComponentRegistry,
        IRelayClient relayClient,
        ReceiveSystem receiveSystem,
        ClientEcsUpdateLoop ecsLoop,
        ClientOwnershipManager ownershipManager,
        PredictionDeltaHooks predictionHooks,
        ClientInternedStringIndex internedStrings,
        ILogger logger)
    {
        _predictionHooks = predictionHooks;
        _internedStrings = internedStrings;
        State = state;
        _netTime = netTime;
        _receiveSystem = receiveSystem;
        _ecsLoop = ecsLoop;
        _ownershipManager = ownershipManager;
        _netComponentRegistry = netComponentRegistry;
        NetEntity = netEntity;
        RelayClient = relayClient;
        Logger = logger;
        this.NetworkedComponentJobRegistry = netJobRegistry;
        Ledger = new ClientLedger(state.World, (NetworkedEntityManager)netEntity, PlayerId.Invalid, logger);
        ((NetworkedEntityManager)netEntity).DeleteGuard = Ledger.MayDelete;

        // NOTE: when an entity is created locally on the client, it's marked with a special tag that allows it to be
        // filtered out by the `ClientSendEntityCreatedSystem`. For all newly created entities, a message is sent to the
        // server.

        ReceiveSystemGroup = new SchedulerSystemGroup("Receive", _receiveSystem);
#if DEBUG
        ReceiveSystemGroup.SetMonitorPerf(true);
#endif

        SyncSystemGroup = new SystemGroup("Sync");
#if DEBUG
        SyncSystemGroup.SetMonitorPerf(true);
#endif


        SendSystemGroup = new SystemGroup("Send");
#if DEBUG
        SendSystemGroup.SetMonitorPerf(true);
#endif

        _clearDirtySystemGroup = new SystemGroup("ClearDirty");
#if DEBUG
        _clearDirtySystemGroup.SetMonitorPerf(true);
#endif
    }

    public virtual void OnScopeStart()
    {
        // When an ECS snapshot message is received, the client applies it to its ECS world. No response is sent to the server.
        RelayClient.AddBuiltInMessageHandler(RelayMessageCode.EcsSnapshot, OnEcsSnapshotMessageHandler, takesOwnership: true);

        // When an ECS delta message is received, the client applies it to its ECS world. No response is sent to the server.
        RelayClient.AddBuiltInMessageHandler(RelayMessageCode.EcsDelta, OnEcsDeltaMessageHandler, takesOwnership: true);

        // When an ECS create entity message is received, the client creates a new entity in its ECS world. No response is sent to the server.
        RelayClient.AddBuiltInMessageHandler(RelayMessageCode.EcsCreateEntity, OnEcsCreateEntityMessageHandler, takesOwnership: true);

        // When an ECS delete entity message is received, the client deletes the entity from its ECS world. No response is sent to the server.
        RelayClient.AddBuiltInMessageHandler(RelayMessageCode.EcsDeleteEntity, OnEcsDeleteEntityMessageHandler, takesOwnership: true);

        // When an ECS change ownership message is received, the client updates the ownership of the entity in its ECS world. No response is sent to the server.
        RelayClient.AddBuiltInMessageHandler(RelayMessageCode.EcsChangeOwnership, OnEcsChangeOwnershipMessageHandler, takesOwnership: true);

        // When an ECS change scope message is received, the client moves an entity it already has into another scope. No response is sent to the server.
        RelayClient.AddBuiltInMessageHandler(RelayMessageCode.EcsChangeScope, OnEcsChangeScopeMessageHandler, takesOwnership: true);

        // When the server says the player left a scope, the client deletes the entities of that scope it still has.
        RelayClient.AddBuiltInMessageHandler(RelayMessageCode.EcsLeaveScope, OnEcsLeaveScopeMessageHandler, takesOwnership: true);

        // When interned strings are received, the client adds them to its copy of the server's index, in order with
        // the messages around them. No response is sent to the server.
        RelayClient.AddBuiltInMessageHandler(RelayMessageCode.EcsInternedStrings, OnEcsInternedStringsMessageHandler, takesOwnership: true);

        // Handled on the receive scheduler, so the disconnect is processed in order with the entity messages around it.
        RelayClient.OnDisconnected += OnDisconnectedHandler;

        // The ledger is told about every area or cell change request, and about the server's confirmation in order with
        // the entity messages around it. Between the two, no entity is created or deleted in a scope the change may
        // leave.
        RelayClient.OnRequestedJoinArea += OnRequestedJoinAreaHandler;
        RelayClient.OnRequestedLeaveArea += OnRequestedLeaveAreaHandler;
        RelayClient.OnRequestedSetActiveCells += OnRequestedSetActiveCellsHandler;
        RelayClient.OnJoinedArea += OnJoinedAreaHandler;
        RelayClient.OnLeftArea += OnAreaChangeConfirmedHandler;
        RelayClient.OnActiveCellsSet += OnActiveCellsSetHandler;

        _ecsLoop.AddSystem(ReceiveSystemGroup);
        _ecsLoop.AddSystem(SyncSystemGroup);
        _ecsLoop.AddSystem(SendSystemGroup);
        _ecsLoop.AddSystem(_clearDirtySystemGroup);

        ReceiveSystemGroup.Add(_receiveSystem);
        SyncSystemGroup.Add(State.System);
        SendSystemGroup.Add(new ClientLedgerSendSystem(State.World, Ledger, NetworkedComponentJobRegistry, RelayClient, Logger));

        // NOTE: iterates over all network components with generics without reflection
        _netComponentRegistry.Accept(new RegisterSystemCallback(this));
    }

    public void Dispose()
    {
        OnDispose();
    }

    protected virtual void OnDispose()
    {
        _ecsLoop.RemoveSystem(SendSystemGroup);
        _ecsLoop.RemoveSystem(SyncSystemGroup);
        _ecsLoop.RemoveSystem(ReceiveSystemGroup);

        RelayClient.RemoveBuiltInMessageHandler(RelayMessageCode.EcsDeleteEntity, OnEcsDeleteEntityMessageHandler);
        RelayClient.RemoveBuiltInMessageHandler(RelayMessageCode.EcsCreateEntity, OnEcsCreateEntityMessageHandler);
        RelayClient.RemoveBuiltInMessageHandler(RelayMessageCode.EcsDelta, OnEcsDeltaMessageHandler);
        RelayClient.RemoveBuiltInMessageHandler(RelayMessageCode.EcsSnapshot, OnEcsSnapshotMessageHandler);
        RelayClient.RemoveBuiltInMessageHandler(RelayMessageCode.EcsChangeOwnership, OnEcsChangeOwnershipMessageHandler);
        RelayClient.RemoveBuiltInMessageHandler(RelayMessageCode.EcsChangeScope, OnEcsChangeScopeMessageHandler);
        RelayClient.RemoveBuiltInMessageHandler(RelayMessageCode.EcsLeaveScope, OnEcsLeaveScopeMessageHandler);
        RelayClient.RemoveBuiltInMessageHandler(RelayMessageCode.EcsInternedStrings, OnEcsInternedStringsMessageHandler);

        RelayClient.OnActiveCellsSet -= OnActiveCellsSetHandler;
        RelayClient.OnLeftArea -= OnAreaChangeConfirmedHandler;
        RelayClient.OnJoinedArea -= OnJoinedAreaHandler;
        RelayClient.OnRequestedSetActiveCells -= OnRequestedSetActiveCellsHandler;
        RelayClient.OnRequestedLeaveArea -= OnRequestedLeaveAreaHandler;
        RelayClient.OnRequestedJoinArea -= OnRequestedJoinAreaHandler;
        RelayClient.OnDisconnected -= OnDisconnectedHandler;
        Ledger.Dispose();
    }

    protected virtual void OnOwnershipChanged(Entity entity) { }

    #region Event handlers

    private void OnDisconnectedHandler(IRelayClientNetworkThreadContext context)
    {
        _receiveSystem.Scheduler.Schedule(static (_, self, reason) =>
        {
            self.State.Disconnected(reason);
            self.Ledger.Reset();
        }, this, context.LastDisconnectedReason);
    }

    private void OnRequestedJoinAreaHandler(AreaId area) => OnRequestedLeaveAreaHandler();

    private void OnRequestedLeaveAreaHandler() => Tell(static (ledger, _) => ledger.AreaChangeRequested(), []);

    // While an area change is unconfirmed the ledger would refuse the request. It is sent anyway and the server applies
    // it after the area change. The ledger does not need to record it, because it already blocks every scope outside
    // the global one until the area change is confirmed.
    private void OnRequestedSetActiveCellsHandler(Api.Helpers.ReadOnlyList<CellId> cells)
        => Tell(static (ledger, asked) =>
        {
            if (ledger.MayChangeCells)
                ledger.ActiveCellsRequested(asked);
        }, [.. cells]);

    // On the ECS thread the ledger is told immediately, so nothing created afterwards can be sent before the request is
    // recorded. On another thread the call is queued on the receive scheduler, which also delivers the server's answer,
    // so the two stay in order.
    private void Tell(Action<ClientLedger, CellId[]> request, CellId[] cells)
    {
        if (State.Archetypes.IsOnOwnThread)
            request(Ledger, cells);
        else
            _receiveSystem.Scheduler.Schedule(static (_, self, request0, cells0) => request0(self.Ledger, cells0), this, request, cells);
    }

    private void OnJoinedAreaHandler(IRelayClientNetworkThreadContext context, FullAreaId area) => OnAreaChangeConfirmedHandler(context);

    private void OnAreaChangeConfirmedHandler(IRelayClientNetworkThreadContext context)
        => _receiveSystem.Scheduler.Schedule(static (_, self) => self.Ledger.AreaChangeConfirmed(), this);

    private void OnActiveCellsSetHandler(IRelayClientNetworkThreadContext context)
        => _receiveSystem.Scheduler.Schedule(static (_, self) => self.Ledger.CellChangeConfirmed(), this);

    // A handler that reads a message on the ECS thread hands it over with its reader, which that thread then releases.

    protected void OnEcsSnapshotMessageHandler(ServerEventHeader header, NetDataReader reader)
    {
        _receiveSystem.Scheduler.Schedule(static (_, self, reader0) =>
        {
            try
            {
                var scopeNetId = reader0.Get<NetworkId>();
                if (!TryReadMetas(reader0, out var metas))
                {
                    self.Logger.LogError("Dropped the snapshot of scope {Scope}: it is cut short or broken at its number of entities", scopeNetId);
                    return;
                }

                // The snapshot of an area or a cell contains its scope entity. A player's scope entity was already received
                // in the global snapshot.
                MetadataComponent? scopeMeta = null;
                foreach (var meta in metas)
                {
                    if (scopeNetId != default && meta.NetId == scopeNetId)
                        scopeMeta = meta;
                }

                if (scopeNetId != default && scopeMeta is null && !self.NetEntity.TryGetEntityByNetworkId(scopeNetId, out var held))
                {
                    self.Logger.LogWarning("Dropped the snapshot of scope {Scope}, whose entity is not here", scopeNetId);
                    return;
                }

                if (self.RelayClient.PlayerId is { } playerId)
                    self.Ledger.LocalPlayer = playerId;
                var scope = self.Ledger.ApplyEnterScope(scopeNetId, scopeMeta);
                var players = self.Create(scopeNetId, metas);
                self.NetworkedComponentJobRegistry.ApplySnapshot(reader0);
                self.State.ScopeEntered(scope);
                foreach (var player in players)
                    self.State.PlayerEntityArrived(player);
            }
            finally
            {
                reader0.Release();
            }
        }, this, reader);
    }

    // NOTE: Someone else created an entity, and we are notified about it
    protected void OnEcsCreateEntityMessageHandler(ServerEventHeader header, NetDataReader reader)
    {
        _receiveSystem.Scheduler.Schedule(static (_, self, reader0) =>
        {
            try
            {
                var scopeNetId = reader0.Get<NetworkId>();
                if (scopeNetId != default && !self.NetEntity.TryGetEntityByNetworkId(scopeNetId, out var held))
                {
                    self.Logger.LogWarning("Dropped entities created in scope {Scope}, which is not here", scopeNetId);
                    return;
                }

                if (!TryReadMetas(reader0, out var metas))
                {
                    self.Logger.LogError("Dropped entities created in scope {Scope}: the message is cut short or broken at their number", scopeNetId);
                    return;
                }

                var players = self.Create(scopeNetId, metas);
                self.NetworkedComponentJobRegistry.ApplySnapshot(reader0);
                foreach (var player in players)
                    self.State.PlayerEntityArrived(player);
            }
            finally
            {
                reader0.Release();
            }
        }, this, reader);
    }

    // False when there cannot be as many as the message says
    private static bool TryReadMetas(NetDataReader reader, out MetadataComponent[] metas)
    {
        var ok = reader.TryGetUIntCount(out var count);
        metas = new MetadataComponent[count];
        for (var i = 0; i < metas.Length; i++)
            metas[i] = MetadataComponent.Deserialize(reader);
        return ok;
    }

    // Applies every entity except the scope's own. Returns the player entities that did not exist here before.
    private List<Entity> Create(NetworkId scopeNetId, MetadataComponent[] metas)
    {
        var players = new List<Entity>();
        foreach (var meta in metas)
        {
            if (scopeNetId != default && meta.NetId == scopeNetId)
                continue;

            var isNew = !NetEntity.TryGetEntityByNetworkId(meta.NetId, out _);
            var entity = Ledger.ApplyCreate(scopeNetId, meta);
            if (isNew && entity.HasComponent<PlayerScopeComponent>())
                players.Add(entity);
        }

        return players;
    }

    protected void OnEcsLeaveScopeMessageHandler(ServerEventHeader header, NetDataReader reader)
    {
        var scopeNetId = reader.Get<NetworkId>();
        reader.Release();
        _receiveSystem.Scheduler.Schedule(static (_, self, scopeNetId0) =>
        {
            if (self.NetEntity.TryGetEntityByNetworkId(scopeNetId0, out var scope))
                self.State.ScopeLeaving(scope.Value);
            self.Ledger.ApplyLeaveScope(scopeNetId0);
        }, this, scopeNetId);
    }

    // NOTE: Someone else deleted an entity, and we are notified about it
    protected void OnEcsDeleteEntityMessageHandler(ServerEventHeader header, NetDataReader reader)
    {
        var netId = reader.Get<NetworkId>();
        reader.Release();
        _receiveSystem.Scheduler.Schedule(static (_, self, netId0) =>
        {
            if (self.NetEntity.TryGetEntityByNetworkId(netId0, out var entity) && entity.Value.HasComponent<PlayerScopeComponent>())
                self.State.ScopeLeaving(entity.Value);
            self.Ledger.ApplyDelete(netId0);
        }, this, netId);
    }

    protected void OnEcsChangeOwnershipMessageHandler(ServerEventHeader header, NetDataReader reader)
    {
        _receiveSystem.Scheduler.Schedule(static (_, self, reader0) =>
        {
            try
            {
                var newOwner = reader0.Get<PlayerId>();
                while (reader0.TryGetNetworkId(out var netId))
                {
                    // The server sends an ownership message after every scope change, even when the owner is the same, so
                    // an unchanged owner is skipped.
                    if (!self.NetEntity.TryGetEntityByNetworkId(netId, out var entity)
                        || entity.Value.GetComponent<MetadataComponent>().Owner == newOwner)
                    {
                        continue;
                    }

                    self.Ledger.ApplyOwnerChange(netId, newOwner);
                    self.OnOwnershipChanged(entity.Value);
                }
            }
            finally
            {
                reader0.Release();
            }
        }, this, reader);
    }

    protected void OnEcsChangeScopeMessageHandler(ServerEventHeader header, NetDataReader reader)
    {
        var netId = reader.Get<NetworkId>();
        var scopeNetId = reader.Get<NetworkId>();
        reader.Release();
        _receiveSystem.Scheduler.Schedule(static (_, self, netId0, scopeNetId0) =>
        {
            if (self.NetEntity.TryGetEntityByNetworkId(netId0, out var entity))
                self.Ledger.ApplyScopeChange(scopeNetId0, entity.Value.GetComponent<MetadataComponent>());
            else
                self.Logger.LogWarning("Received change scope event for locally non-existent entity: {Id}", netId0);
        }, this, netId, scopeNetId);
    }

    protected void OnEcsInternedStringsMessageHandler(ServerEventHeader header, NetDataReader reader)
    {
        _receiveSystem.Scheduler.Schedule(static (_, self, reader0) =>
        {
            try
            {
                self._internedStrings.ApplyAppend(reader0);
            }
            finally
            {
                reader0.Release();
            }
        }, this, reader);
    }

    protected void OnEcsDeltaMessageHandler(ServerEventHeader header, NetDataReader reader)
    {
        _receiveSystem.Scheduler.Schedule(static (_, self, reader0) =>
        {
            try
            {
                var serverTime = reader0.GetUInt();
                self._netTime.SetObservedTime(serverTime);
                self.NetworkedComponentJobRegistry.ApplyDelta(reader0);
            }
            finally
            {
                reader0.Release();
            }
        }, this, reader);
    }

    #endregion
}