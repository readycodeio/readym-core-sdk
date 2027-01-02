using ReadyM.Api.Idents;
using ReadyM.SDK.Events;

namespace ReadyM.SDK.Server.Events;

/// <summary>Allows raising game events from the server, as a player or in a dimension too.</summary>
/// <remarks>
/// Local events use <see cref="DimensionId.Main"/> for both Raise and RaiseAs.
/// Use RaiseIn to supply another dimension. Handlers and sends run during server message processing.
/// </remarks>
public interface IServerGameEvents : IGameEvents
{
    /// <summary>
    /// Raises it as though <paramref name="origin"/> did, so handlers cannot tell it from that player's own event. The
    /// policy check is skipped, because the server vouched for it.
    /// </summary>
    /// <remarks>
    /// Useful for implementing server-side bots or AI that act on behalf of a player,
    /// or for a server-side mod that wants to raise an event as though it came from a player.
    /// </remarks>
    void RaiseAs<T>(PlayerId origin, T networkEvent) where T : struct, IGameEvent;

    /// <summary>
    /// Raises it from the server in <paramref name="dimension"/>, for an event with no subject, which
    /// <see cref="IGameEvents.Raise{T}"/> puts in the main dimension. An area or cell the event names by id is
    /// that dimension's.
    /// </summary>
    /// <exception cref="System.ArgumentException">A replicated event names a subject or place in another dimension.</exception>
    void RaiseIn<T>(DimensionId dimension, T networkEvent) where T : struct, IGameEvent;
}
