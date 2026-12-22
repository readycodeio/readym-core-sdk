using LiteNetLib;
using ReadyM.Api.Idents;
using ReadyM.SDK.Archetypes.Core;
using ReadyM.SDK.Entities;

namespace ReadyM.SDK.Server.Events;

/// <summary>
/// The server's events: players connecting and moving, and areas and cells coming and going. An area or cell event
/// names it by its full id, which holds its dimension.
/// </summary>
public interface IServerEvents
{
    /// <summary>Fires when a player has connected and their player entity exists, with their ReadyM id.</summary>
    event Action<Player, Guid>? OnPlayerConnected;

    /// <summary>Fires when a player has left or dropped, after they left their area.</summary>
    event Action<Player, Guid, DisconnectReason>? OnPlayerDisconnected;

    /// <summary>Fires when an area comes into use, as the first player enters it.</summary>
    event Action<Area>? OnAreaCreated;

    /// <summary>Fires when the last player has left an area, unless the server keeps it while empty.</summary>
    event Action<Area>? OnAreaDeleted;

    /// <summary>Fires when any player enters an area, the first one included.</summary>
    event Action<PlayerId, FullAreaId>? OnPlayerJoinedArea;

    /// <summary>Fires before a player leaves an area, while its entities there are still where they were.</summary>
    event Action<PlayerId, FullAreaId>? OnPlayerLeavingArea;

    /// <summary>Fires when any player leaves an area.</summary>
    event Action<PlayerId, FullAreaId>? OnPlayerLeftArea;

    /// <summary>Fires when an entity got another owner: entity, new owner.</summary>
    event Action<EntityHandle, PlayerId>? OnEntityOwnerChanged;

    /// <summary>Fires when a cell comes into use, as the first player loads it.</summary>
    event Action<Cell>? OnCellCreated;

    /// <summary>Fires when the last player has unloaded a cell, unless the server keeps it while empty.</summary>
    event Action<Cell>? OnCellDeleted;

    /// <summary>Fires when any player loads a cell, the first one included.</summary>
    event Action<PlayerId, FullCellId>? OnPlayerActivatedCell;

    /// <summary>Fires when any player unloads a cell.</summary>
    event Action<PlayerId, FullCellId>? OnPlayerDeactivatedCell;

    /// <summary>
    /// Raised once, when the world entity exists. A mod's Init runs before that, so this is the earliest point at which
    /// world values can be written.
    /// </summary>
    event Action<World>? OnWorldCreated;

    /// <summary>
    /// Fires when a player's dimension changes: player, from, to. Raised
    /// while the player still stands where they were.
    /// </summary>
    event Action<PlayerId, DimensionId, DimensionId>? OnPlayerDimensionChanged;

    /// <summary>
    /// Fires when an entity has moved from one dimension to another: entity, from, to.
    /// </summary>
    event Action<EntityHandle, DimensionId, DimensionId>? OnEntityDimensionChanged;
}
