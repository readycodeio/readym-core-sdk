using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using LiteNetLib;
using LiteNetLib.Utils;
using Microsoft.Extensions.Logging;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Multiplayer.Accounting;
using ReadyM.Api.Multiplayer.Client;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.ECS.Jobs;
using ReadyM.Api.Multiplayer.Extensions;
using ReadyM.Api.Multiplayer.Protocol.Enums;
using ReadyM.SDK.Client.Relay.Accounting;

namespace ReadyM.SDK.Client.Relay.ECS.Systems;

/// <summary>
/// Sends the server the entries of the client's ledger: creates, one entry per scope, and deletes. ECS thread only.
/// </summary>
internal sealed class ClientLedgerSendSystem(EntityStore world, ClientLedger ledger, NetworkedComponentJobRegistry jobs, IRelayClient relay, ILogger logger) : BaseSystem
{
    private readonly List<LedgerEntry> _batch = [];
    private readonly NetDataWriter _writer = new();

    protected internal override void OnUpdateGroup()
    {
        _batch.Clear();
        foreach (var entry in ledger.Pending)
            _batch.Add(entry);

        foreach (var entry in _batch)
        {
            // A failed entry is still reported as sent. If it stayed pending, the ledger would refuse every later
            // change.
            try
            {
                if (entry.Kind == LedgerEntryKind.Create)
                    SendCreate(entry);
                else
                    SendDeletes(entry);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Could not send ledger entry {Id} ({Kind}) of scope {Scope}, the server misses it", entry.Id, entry.Kind, entry.ScopeNetId);
            }

            ledger.Sent(entry);
        }

        // Reading Pending here rebuilds the entries and ends the round, so entities created later start a new round. It
        // should be empty now. Entities held back until the server confirms a change do not count as pending.
        if (ledger.Pending.Count > 0)
            logger.LogError("The entity ledger still owes the server {Count} entries after every send", ledger.Pending.Count);
    }

    // The entry's entities are all unsent entities in its scope. The filter below selects the same set for the
    // component data.
    private void SendCreate(in LedgerEntry entry)
    {
        var entities = ledger.Entities(entry);
        if (entities.Count == 0)
            return;

        var unsent = new QueryFilter().AllTags(Tags.Get<LocallyCreatedEntityTag>());
        var filter = entry.Scope == default
            ? unsent.WithoutAnyComponents(ComponentTypes.Get<InScopeComponent>())
            : unsent.HasValue<InScopeComponent, Entity>(entry.Scope);

        _writer.Reset();
        _writer.PutMessageCode(RelayMessageCode.EcsCreateEntity);
        _writer.Put(entry.ScopeNetId);
        _writer.Put((uint)entities.Count);
        foreach (var entity in entities)
            MetadataComponent.Serialize(entity.GetComponent<MetadataComponent>(), _writer);
        jobs.WriteSnapshot(world.Query<MetadataComponent>(filter).Store, filter, null, _writer);
        relay.SendRawMessage(_writer, DeliveryMethod.ReliableOrdered);
    }

    private void SendDeletes(in LedgerEntry entry)
    {
        foreach (var netId in entry.NetIds)
            relay.SendMessageToServer(RelayMessageCode.EcsDeleteEntity, netId, DeliveryMethod.ReliableOrdered);
    }
}
