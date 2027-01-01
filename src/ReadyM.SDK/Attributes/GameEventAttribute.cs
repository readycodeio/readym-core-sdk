namespace ReadyM.SDK.Attributes;

/// <summary>
/// Declares a struct as a game event, which any mod may validate, change, cancel, or observe.
/// </summary>
/// <remarks>
/// Declare it where you use it, as a component: in your mod's Common project when both the client and the server need it. Its members
/// are partial properties with a getter and a setter. A getter copies the event when the event is passed by <c>in</c>, so copy a large
/// member to a local before a loop reads it.
/// </remarks>
/// <example><c>[GameEvent(Replication.OwnershipBased, Scope = EventScope.Area)]</c></example>
/// <param name="replication">Who may raise the event, which the server always can, or None for a local event.</param>
[AttributeUsage(AttributeTargets.Struct)]
public sealed class GameEventAttribute(Replication replication) : Attribute
{
    /// <summary>Who may raise the event, or None for a local event.</summary>
    public Replication Replication { get; } = replication;

    /// <summary>
    /// Which way the event goes between the game and the ECS, when its data is native. Left out, it is what the Replication forces,
    /// else <see cref="Propagation.AllDirections"/>. An event the game takes no part in states none.
    /// </summary>
    public Propagation Propagation { get; set; }

    /// <summary>Who receives the event. Every event that is sent states it, and a local event does not.</summary>
    public EventScope Scope { get; set; }

    /// <summary>
    /// An optional, serializable type, that is sent back to the client when the event is cancelled.
    /// Used to return a reason for the cancellation, or to return a value that the client can use to recover from the cancellation.
    /// </summary>
    public Type? Reject { get; set; }
}
