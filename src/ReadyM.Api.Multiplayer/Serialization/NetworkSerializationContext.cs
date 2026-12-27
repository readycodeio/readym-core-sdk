using Microsoft.Extensions.Logging;
using ReadyM.Api.Multiplayer.ECS.Managers;
using ReadyM.Api.Multiplayer.Interning;

namespace ReadyM.Api.Multiplayer.Serialization;

/// <summary>What serializers need from outside a value to write or read it.</summary>
public readonly struct NetworkSerializationContext
{
    internal NetworkSerializationContext(
        IInternedStringIndex internedStrings, INetworkedEntityManager entities, ILogger logger, string source)
    {
        InternedStrings = internedStrings;
        Entities = entities;
        Logger = logger;
        Source = source;
    }

    internal IInternedStringIndex InternedStrings { get; }

    /// <summary>Finds entities by network id and back; null while a component is only read past.</summary>
    internal INetworkedEntityManager? Entities { get; init; }

    internal ILogger Logger { get; }

    /// <summary>The component, event or RPC being written or read, for errors.</summary>
    internal string Source { get; }
}
