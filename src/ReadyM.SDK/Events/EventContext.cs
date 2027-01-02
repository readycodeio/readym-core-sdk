using System.ComponentModel;
using ReadyM.Api.Idents;

namespace ReadyM.SDK.Events;

/// <summary>What a game event handler is told about the event besides its members.</summary>
public readonly struct EventContext
{
    internal EventContext(PlayerId origin, bool isRaisingClient, EventCancellation cancellation, DimensionId dimension)
    {
        Origin = origin;
        IsRaisingClient = isRaisingClient;
        Cancellation = cancellation;
        EventDimension = dimension;
    }

    /// <summary>
    /// A local server event uses the main dimension unless RaiseIn specified another. A replicated event
    /// uses the sender's dimension or the one the server resolved for it. Clients pass Invalid.
    /// </summary>
    internal DimensionId EventDimension { get; }

    /// <summary>The server's connection at receipt or RaiseAs, for a possible refusal. Zero means no connection.</summary>
    internal long OriginConnection { get; init; }

    /// <summary>Who raised it: a player, or <see cref="PlayerId.Server"/>.</summary>
    public PlayerId Origin { get; }

    /// <exclude />
    /// <summary>Whether this machine is the client that raised the event. Read by <c>SkipOnRaisingClient</c>.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public bool IsRaisingClient { get; }

    /// <summary>On <c>Stage.Rejected</c>, the unique ID of the mod that cancelled the event.</summary>
    public string CancelledBy => Cancellation.CancelledBy;

    /// <exclude />
    [EditorBrowsable(EditorBrowsableState.Never)]
    public bool IsCancelled => Cancellation.IsCancelled;

    /// <exclude />
    [EditorBrowsable(EditorBrowsableState.Never)]
    public object? CancellationReason => Cancellation.Reason;

    internal EventCancellation Cancellation { get; }

    /// <summary>
    /// Cancels the event with a reason of the type its declaration named. Rejected runs instead of Apply and Observe.
    /// For a replicated event the reason reaches the origin.
    /// </summary>
    public void Cancel<TReason>(TReason reason) => Cancellation.Cancel(reason);

    /// <summary>Cancels the event without a reason. Rejected runs instead of Apply and Observe.</summary>
    public void Cancel() => Cancellation.Cancel(null);
}
