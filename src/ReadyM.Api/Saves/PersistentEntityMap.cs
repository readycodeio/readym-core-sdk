using System.Collections.Generic;
using Friflo.Engine.ECS;
using ReadyM.Api.ECS.Values;

namespace ReadyM.Api.Saves;

internal sealed class PersistentEntityMap
{
    private readonly Dictionary<PersistentId, Entity> _byId = [];

    public void Add(PersistentId id, Entity entity) => _byId[id] = entity;

    public Entity Resolve(PersistentId id) => _byId.TryGetValue(id, out var entity) ? entity : default;
}
