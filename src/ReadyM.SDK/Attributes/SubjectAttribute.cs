namespace ReadyM.SDK.Attributes;

/// <summary>
/// Marks the member holding the entity a game event is about. <see cref="Replication.OwnershipBased"/> checks its owner, and
/// <see cref="EventScope.Area"/> and <see cref="EventScope.Cell"/> take their audience from it when the event names
/// no area or cell of its own. With <see cref="Propagation.OwnershipBased"/> its owner's game reports the event, and the
/// others' games do it.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class SubjectAttribute : Attribute;
