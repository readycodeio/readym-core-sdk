namespace ReadyM.SDK.Attributes;

/// <summary>
/// The equal <see cref="GameEventAttribute"/>, under the same rules, except that its members may be plain properties. <see cref="Policy.SubjectOwner"/> is
/// <see cref="Replication.OwnershipBased"/>, and <see cref="Policy.AreaMaster"/> and <see cref="Policy.CellMaster"/> are
/// <see cref="Replication.MasterClientBased"/>.
/// </summary>
/// <remarks>
/// A nullable entity member set to a shape without an entity is sent as null when it is a partial property. A plain property throws.
/// </remarks>
/// <param name="scope">Who receives the event.</param>
/// <param name="policy">Which players can raise the event. The server always can.</param>
[Obsolete("Use [GameEvent(replication, Scope = ...)].")]
[AttributeUsage(AttributeTargets.Struct)]
public sealed class NetworkedEventAttribute(EventScope scope, Policy policy) : Attribute
{
    /// <summary>Who receives the event.</summary>
    public EventScope Scope { get; } = scope;

    /// <summary>Who may raise the event.</summary>
    public Policy Policy { get; } = policy;

    /// <summary>
    /// An optional, serializable type, that is sent back to the client when the event is cancelled.
    /// Used to return a reason for the cancellation, or to return a value that the client can use to recover from the cancellation.
    /// </summary>
    public Type? Reject { get; set; }
}
