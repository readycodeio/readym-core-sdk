using ReadyM.Api.Idents;
using ReadyM.SDK.Attributes;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Server.Entities;

namespace ReadyM.SDK.Server.Events;

/// <summary>Decides whether a player may raise an event, before any handler runs.</summary>
internal sealed class ServerNetworkedEventPolicy(ServerEventScopes scopes)
{
    /// <param name="replication">The event's declared rule for who may raise it.</param>
    /// <param name="subject">The entity the event marks <c>[Subject]</c>, or null.</param>
    /// <param name="area">The area the event marks <c>[Area]</c>, or null.</param>
    /// <param name="cell">The cell the event marks <c>[Cell]</c>, or null.</param>
    /// <param name="origin">The player whose connection the event arrived on.</param>
    /// <param name="dimension">The origin's dimension: a player names only places in it.</param>
    /// <exception cref="ArgumentOutOfRangeException">The replication checks a member the event does not have.</exception>
    public bool Allows(
        Replication replication, EntityHandle? subject, FullAreaId? area, FullCellId? cell, PlayerId origin,
        DimensionId dimension)
    {
        if (origin == PlayerId.Server)
            return true;

        if (area is { } namedArea && namedArea.Dimension != dimension
            || cell is { } namedCell && namedCell.Dimension != dimension)
        {
            return false;
        }

        return replication switch
        {
            Replication.Anyone => true,
            Replication.ServerAuthoritative => false,
            Replication.OwnershipBased => Required(subject, "[Subject]").TryGetOwner(out var owner) && owner == origin,
            // It names one of the two, which NEVT007 sees to
            Replication.MasterClientBased => cell is { } named
                ? scopes.TryFindCell(named, out var inCell) && inCell.MasterClient == origin
                : scopes.TryFindArea(Required(area, "[Area] or [Cell]"), out var inArea) && inArea.MasterClient == origin,
            _ => throw new ArgumentOutOfRangeException(nameof(replication), replication, "Unhandled replication of a networked event."),
        };
    }

    // The generator refuses these declarations (NEVT004, NEVT007, NEVT016), so a miss means the two disagree
    private static TMember Required<TMember>(TMember? member, string marker) where TMember : struct
        => member ?? throw new ArgumentOutOfRangeException(
            nameof(member), $"This replication checks the event's {marker} member, and the event has none.");
}
