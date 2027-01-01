namespace ReadyM.SDK.Attributes;

/// <summary>
/// Stores this event's values in a struct that already exists, instead of one generated for it. Each member needs a writable field
/// of its name and type: a <c>RawEntity</c> for an entity, and a byte for a bool.
/// Data that C++ reads is marked <c>[NativeEvent]</c> and implements the mapping tag of the event's
/// <see cref="Propagation"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Struct)]
internal sealed class ExplicitGameEventDataAttribute(Type data) : Attribute
{
    public Type Data { get; } = data;
}
