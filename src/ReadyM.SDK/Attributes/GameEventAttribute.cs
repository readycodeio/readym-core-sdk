namespace ReadyM.SDK.Attributes;

/// <summary>
/// Declares a struct as a game event, which any mod may validate, change, cancel, or observe.
/// </summary>
/// <remarks>
/// Declare it in your mod's Common project, so both sides can refer to it. Its members are partial properties with a getter and a
/// setter. A getter copies the event when the event is passed by <c>in</c>, so copy a large member to a local before a loop reads it.
/// </remarks>
/// <example><c>[GameEvent(Replication.OwnershipBased, Scope = EventScope.Area)]</c></example>
/// <param name="replication">Who may raise the event. The server always can.</param>
[AttributeUsage(AttributeTargets.Struct)]
public sealed class GameEventAttribute(Replication replication) : Attribute
{
    /// <summary>Who may raise the event.</summary>
    public Replication Replication { get; } = replication;

    /// <summary>Who receives the event.</summary>
    public EventScope Scope { get; set; }

    /// <summary>
    /// An optional, serializable type, that is sent back to the client when the event is cancelled.
    /// Used to return a reason for the cancellation, or to return a value that the client can use to recover from the cancellation.
    /// </summary>
    public Type? Reject { get; set; }
}
