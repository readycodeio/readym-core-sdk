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

/// <summary>Sends the server what the client's ledger owes it: the player's creates, by scope, and its deletes. ECS thread only.</summary>
internal sealed class ClientLedgerSendSystem(Store world, ClientLedger ledger, NetworkedComponentJobRegistry jobs, IRelayClient relay, ILogger logger) : BaseSystem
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
            // Reported as sent even when it failed: an entry left pending makes the ledger refuse every change after it.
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

        // Ends the round here, so that what is created next starts a new one. Nothing is owed by now; what is held
        // back for the server's answer is not owed yet.
        if (ledger.Pending.Count > 0)
            logger.LogError("The entity ledger still owes the server {Count} entries after every send", ledger.Pending.Count);
    }

    // An entry's entities are every unsent one in its scope, which is what the filter picks for the components.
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
