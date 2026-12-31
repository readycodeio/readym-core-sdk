namespace ReadyM.SDK.Attributes;

/// <summary>
/// Stores this event's values in a struct that already exists, instead of one generated for it. Each member needs a writable field
/// of its name and type: a <c>RawEntity</c> for an entity, and a byte for a bool.
/// </summary>
[AttributeUsage(AttributeTargets.Struct)]
public sealed class ExplicitGameEventDataAttribute(Type data) : Attribute
{
    public Type Data { get; } = data;
}
