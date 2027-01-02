using ReadyM.Api.Idents;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Archetypes.Core;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Server.Entities;

namespace ReadyM.SDK.Server.Events;

/// <summary>Tracks player connections and finds the areas and cells a server event names or belongs to.</summary>
internal sealed class ServerEventScopes(IEntityApi api)
{
    // A reconnect can keep both the player id and the player entity. Only the connection changes.
    private readonly Dictionary<PlayerId, long> _connections = [];
    private long _nextConnection;

    public void PlayerConnected(PlayerId player) => _connections[player] = ++_nextConnection;

    public void PlayerDisconnected(PlayerId player) => _connections.Remove(player);

    public long ConnectionOf(PlayerId player) => _connections.GetValueOrDefault(player);

    public bool TryFindArea(FullAreaId id, out Area area) => TryFind(id, out area);

    public bool TryFindCell(FullCellId id, out Cell cell) => TryFind(id, out cell);

    /// <summary>The entity's dimension; the main one where the host keeps none.</summary>
    public DimensionId DimensionOf(EntityHandle entity)
        => (api as ModServerEntityApi)?.DimensionOf(entity.RawEntity) ?? DimensionId.Main;

    /// <summary>The area the entity is in, directly or through its cell.</summary>
    public bool TryFindAreaOf(EntityHandle entity, out FullAreaId area)
    {
        var found = ScopeLookup.TryFind<Area>(api, entity, out var scope);
        area = found ? scope.FullAreaId : default;

        return found;
    }

    public bool TryFindCellOf(EntityHandle entity, out FullCellId cell)
    {
        var found = ScopeLookup.TryFind<Cell>(api, entity, out var scope);
        cell = found ? scope.FullCellId : default;

        return found;
    }

    private bool TryFind<TScope, TId>(TId id, out TScope scope)
        where TScope : struct, IArchetypeQueryable, IIndexed<TId>
    {
        // On the scope's own struct type: a constrained call, so nothing is boxed
        var finder = new EntityApiIndexFinder<TId>(api);

        if (default(TScope).TryFind(ref finder, id, out var raw))
        {
            scope = new TScope { Handle = new EntityHandle(raw, api) };
            return true;
        }

        scope = default;
        return false;
    }
}
