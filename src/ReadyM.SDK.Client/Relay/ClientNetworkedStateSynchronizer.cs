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
                    id, owner._netTime, deliveryMethod, owner.RelayClient, owner._predictionHooks.For<T>()));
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
    protected readonly NetworkedComponentJobRegistry NetworkedComponentJobRegistry;
    private readonly ClientEcsUpdateLoop _ecsLoop;
    private readonly ClientOwnershipManager _ownershipManager;
    private readonly ReceiveSystem _receiveSystem;
    private readonly INetworkedComponentRegistry _netComponentRegistry;

    private readonly SystemGroup _clearDirtySystemGroup;

    /// <summary>What the server has let the local player see, and what the player's own creates and deletes owe the server.</summary>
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
        ILogger logger)
    {
        _predictionHooks = predictionHooks;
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
        RelayClient.AddBuiltInMessageHandler(RelayMessageCode.EcsSnapshot, OnEcsSnapshotMessageHandler);

        // When an ECS delta message is received, the client applies it to its ECS world. No response is sent to the server.
        RelayClient.AddBuiltInMessageHandler(RelayMessageCode.EcsDelta, OnEcsDeltaMessageHandler);

        // When an ECS create entity message is received, the client creates a new entity in its ECS world. No response is sent to the server.
        RelayClient.AddBuiltInMessageHandler(RelayMessageCode.EcsCreateEntity, OnEcsCreateEntityMessageHandler);

        // When an ECS delete entity message is received, the client deletes the entity from its ECS world. No response is sent to the server.
        RelayClient.AddBuiltInMessageHandler(RelayMessageCode.EcsDeleteEntity, OnEcsDeleteEntityMessageHandler);

        // When an ECS change ownership message is received, the client updates the ownership of the entity in its ECS world. No response is sent to the server.
        RelayClient.AddBuiltInMessageHandler(RelayMessageCode.EcsChangeOwnership, OnEcsChangeOwnershipMessageHandler);

        // When an ECS change scope message is received, the client moves an entity it already has into another scope. No response is sent to the server.
        RelayClient.AddBuiltInMessageHandler(RelayMessageCode.EcsChangeScope, OnEcsChangeScopeMessageHandler);

        // When the server says the player has left a scope, the client deletes what it still holds of it.
        RelayClient.AddBuiltInMessageHandler(RelayMessageCode.EcsLeaveScope, OnEcsLeaveScopeMessageHandler);

        // When interned strings are received, the client adds them to its copy of the server's index, in order with
        // the messages around them. No response is sent to the server.
        RelayClient.AddBuiltInMessageHandler(RelayMessageCode.EcsInternedStrings, OnEcsInternedStringsMessageHandler);

        // The end of a connection is taken in order with the entity messages around it.
        RelayClient.OnDisconnected += OnDisconnectedHandler;

        // The ledger hears of every change of area or cells asked for, and of the server's answer in order with the
        // entity messages around it: in between, the scopes the change may leave take no create and no delete.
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

    // Asked while an area change is unconfirmed, the request still goes out and the server takes it after that change;
    // every scope is held back until then anyway, so there is no cell to mark as being left.
    private void OnRequestedSetActiveCellsHandler(Api.Helpers.ReadOnlyList<CellId> cells)
        => Tell(static (ledger, asked) =>
        {
            if (ledger.MayChangeCells)
                ledger.ActiveCellsRequested(asked);
        }, [.. cells]);

    // A request made on the ECS thread is heard at once, so nothing made after it goes out ahead of the answer; one
    // made on another thread is heard in order with the messages received, which its answer is among.
    private void Tell(Action<ClientLedger, CellId[]> request, CellId[] cells)
    {
        if (State.World.IsOnOwnThread)
            request(Ledger, cells);
        else
            _receiveSystem.Scheduler.Schedule(static (_, self, request0, cells0) => request0(self.Ledger, cells0), this, request, cells);
    }

    private void OnJoinedAreaHandler(IRelayClientNetworkThreadContext context, FullAreaId area) => OnAreaChangeConfirmedHandler(context);

    private void OnAreaChangeConfirmedHandler(IRelayClientNetworkThreadContext context)
        => _receiveSystem.Scheduler.Schedule(static (_, self) => self.Ledger.AreaChangeConfirmed(), this);

    private void OnActiveCellsSetHandler(IRelayClientNetworkThreadContext context)
        => _receiveSystem.Scheduler.Schedule(static (_, self) => self.Ledger.CellChangeConfirmed(), this);

    protected void OnEcsSnapshotMessageHandler(ServerEventHeader header, NetDataReader reader)
    {
        _receiveSystem.Scheduler.Schedule(static (_, self, readerCopy) =>
        {
            var scopeNetId = readerCopy.Get<NetworkId>();
            var metas = ReadMetas(readerCopy);

            // An area's or a cell's snapshot carries its scope entity; a player's is held already, from the global one.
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
            self.NetworkedComponentJobRegistry.ApplySnapshot(readerCopy);
            self.State.ScopeEntered(scope);
            foreach (var player in players)
                self.State.PlayerEntityArrived(player);
        }, this, _receiveSystem.Scheduler.MakeSafe(reader));
    }

    // NOTE: Someone else created an entity, and we are notified about it
    protected void OnEcsCreateEntityMessageHandler(ServerEventHeader header, NetDataReader reader)
    {
        _receiveSystem.Scheduler.Schedule(static (_, self, readerCopy) =>
        {
            var scopeNetId = readerCopy.Get<NetworkId>();
            if (scopeNetId != default && !self.NetEntity.TryGetEntityByNetworkId(scopeNetId, out var held))
            {
                self.Logger.LogWarning("Dropped entities created in scope {Scope}, which is not here", scopeNetId);
                return;
            }

            var players = self.Create(scopeNetId, ReadMetas(readerCopy));
            self.NetworkedComponentJobRegistry.ApplySnapshot(readerCopy);
            foreach (var player in players)
                self.State.PlayerEntityArrived(player);
        }, this, _receiveSystem.Scheduler.MakeSafe(reader));
    }

    private static MetadataComponent[] ReadMetas(NetDataReader reader)
    {
        var metas = new MetadataComponent[reader.GetUInt()];
        for (var i = 0; i < metas.Length; i++)
            metas[i] = MetadataComponent.Deserialize(reader);
        return metas;
    }

    // Applies each entity but the scope's own, and returns the player entities that were not here before.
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
        _receiveSystem.Scheduler.Schedule(static (_, self, scopeNetId) =>
        {
            if (self.NetEntity.TryGetEntityByNetworkId(scopeNetId, out var scope))
                self.State.ScopeLeaving(scope.Value);
            self.Ledger.ApplyLeaveScope(scopeNetId);
        }, this, reader.Get<NetworkId>());
    }

    // NOTE: Someone else deleted an entity, and we are notified about it
    protected void OnEcsDeleteEntityMessageHandler(ServerEventHeader header, NetDataReader reader)
    {
        _receiveSystem.Scheduler.Schedule(static (_, self, netId) =>
        {
            if (self.NetEntity.TryGetEntityByNetworkId(netId, out var entity) && entity.Value.HasComponent<PlayerScopeComponent>())
                self.State.ScopeLeaving(entity.Value);
            self.Ledger.ApplyDelete(netId);
        }, this, reader.Get<NetworkId>());
    }

    protected void OnEcsChangeOwnershipMessageHandler(ServerEventHeader header, NetDataReader reader)
    {
        _receiveSystem.Scheduler.Schedule(static (_, self, readerCopy) =>
        {
            var newOwner = readerCopy.Get<PlayerId>();
            while (readerCopy.TryGetNetworkId(out var netId))
            {
                // A move comes with its owner, changed or not.
                if (!self.NetEntity.TryGetEntityByNetworkId(netId, out var entity)
                    || entity.Value.GetComponent<MetadataComponent>().Owner == newOwner)
                {
                    continue;
                }

                self.Ledger.ApplyOwnerChange(netId, newOwner);
                self.OnOwnershipChanged(entity.Value);
            }
        }, this, _receiveSystem.Scheduler.MakeSafe(reader));
    }

    protected void OnEcsChangeScopeMessageHandler(ServerEventHeader header, NetDataReader reader)
    {
        var netId = reader.Get<NetworkId>();
        var scopeNetId = reader.Get<NetworkId>();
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
        _receiveSystem.Scheduler.Schedule(static (_, self, readerCopy) =>
        {
            self._ecsLoop.InternedStringIndex.ApplyAppend(readerCopy);
        }, this, _receiveSystem.Scheduler.MakeSafe(reader));
    }

    protected void OnEcsDeltaMessageHandler(ServerEventHeader header, NetDataReader reader)
    {
        _receiveSystem.Scheduler.Schedule(static (_, self, readerCopy) =>
        {
            var serverTime = readerCopy.GetUInt();
            self._netTime.SetObservedTime(serverTime);
            self.NetworkedComponentJobRegistry.ApplyDelta(readerCopy);
        }, this, _receiveSystem.Scheduler.MakeSafe(reader));
    }

    #endregion
}