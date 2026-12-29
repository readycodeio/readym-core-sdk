using System;
using System.Linq;
using Friflo.Engine.ECS;
using LiteNetLib.Utils;
using Microsoft.Extensions.Logging;
using ReadyM.Api.ECS.Jobs;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.ECS.Managers;
using ReadyM.Api.Multiplayer.ECS.Values;
using ReadyM.Api.Multiplayer.Extensions;
using ReadyM.Api.Multiplayer.Serialization;

namespace ReadyM.Api.Multiplayer.ECS.Jobs;

internal class ApplySnapshotJob<T>(INetworkedEntityManager netEntity, NetworkSerializationContext context) : IJob<NetDataReader>
    where T : struct, INetworkedComponent
{
    private readonly bool _useSetComponent =
        typeof(T).GetInterfaces().Any(x => x.IsGenericType && x.GetGenericTypeDefinition() == typeof(IIndexedComponent<>));

    private readonly NetworkSerializationContext _context = context;
    private readonly NetworkSerializationContext _skipping = context with { Entities = null };

    [ThreadStatic]
    private static T _skipInstance;

    public void Execute(NetDataReader reader)
    {
        if (!reader.TryGetUInt(out var entityCount))
        {
            Drop(reader, default);
            return;
        }

        for (uint i = 0; i < entityCount; i++)
        {
            if (!reader.TryGetNetworkId(out var netId))
            {
                Drop(reader, netId);
                return;
            }

            if (!netEntity.TryGetEntityByNetworkId(netId, out var entity))
            {
                // snapshots are required to create entities, so if we don't have the entity, we skip the delta
                if (!_skipInstance.TryReadNetwork(reader, in _skipping))
                {
                    Drop(reader, netId);
                    return;
                }

                continue;
            }

            // STOP! DO NOT CHANGE this block without consulting the people maintaining networked components and native
            // components!
            // - Networked components have internal delta calculation that depends on in-place changes.
            // This doesn't apply here because CURRENTLY clients never send snapshots of anything to the server.
            // - Native components have allocations that need to be DISPOSED first, without that we leak memory.
            // YES, all fields of `comp` will be overwritten BUT deltas should still be correctly updated.
            bool ok;
            if (_useSetComponent)
            {
                if (entity.Value.HasComponent<T>())
                {
                    var comp = entity.Value.GetComponent<T>();
                    ok = comp.TryReadNetworkTracking(reader, in _context, entity.Value.Id);
                    if (ok)
                        entity.Value.Set(comp);
                }
                else
                {
                    var comp = default(T);
                    ok = comp.TryReadNetwork(reader, in _context);
                    if (ok)
                        entity.Value.AddComponent(comp);
                }
            }
            else
            {
                if (entity.Value.HasComponent<T>())
                {
                    ref var comp = ref entity.Value.GetComponent<T>();
                    ok = comp.TryReadNetworkTracking(reader, in _context, entity.Value.Id);
                }
                else
                {
                    var comp = default(T);
                    ok = comp.TryReadNetwork(reader, in _context);
                    if (ok)
                        entity.Value.AddComponent(comp);
                }
            }

            if (!ok)
            {
                Drop(reader, netId);
                return;
            }
        }
    }

    // Nothing after the broken part can be read, so the readers of the rest find the end of the message
    private void Drop(NetDataReader reader, NetworkId netId)
    {
        _context.Logger.LogError("The {Component} of {NetId} is cut short or broken, dropping the rest of the message", _context.Source, netId);
        reader.SkipBytes(reader.AvailableBytes);
    }
}
