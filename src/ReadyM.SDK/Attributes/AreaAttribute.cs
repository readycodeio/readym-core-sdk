namespace ReadyM.SDK.Attributes;

/// <summary>
/// Marks the member naming the area a game event is in, a <c>FullAreaId</c> or an <c>Area</c>. An
/// <see cref="EventScope.Area"/> event goes to it rather than to the subject's area, and a
/// <see cref="Replication.MasterClientBased"/> event is checked against its master.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class AreaAttribute : Attribute;
