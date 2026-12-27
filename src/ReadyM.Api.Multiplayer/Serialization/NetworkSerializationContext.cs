using ReadyM.Api.Multiplayer.Interning;

namespace ReadyM.Api.Multiplayer.Serialization;

/// <summary>What serializers need from outside a value to write or read it.</summary>
public readonly struct NetworkSerializationContext
{
    internal NetworkSerializationContext(IInternedStringIndex internedStrings) => InternedStrings = internedStrings;

    internal IInternedStringIndex InternedStrings { get; }
}
