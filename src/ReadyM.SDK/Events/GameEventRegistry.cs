using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;
using ReadyM.Api.Multiplayer.ECS.Managers;
using ReadyM.Api.Multiplayer.Interning;
using ReadyM.Api.Multiplayer.Serialization;

namespace ReadyM.SDK.Events;

internal interface IGameEventRegistration
{
    GameEventAccess Register(GameEventQueue queue);
}

internal sealed class LocalGameEventRegistration<T> : IGameEventRegistration where T : struct, IGameEvent
{
    public GameEventAccess Register(GameEventQueue queue) => new GameEventAccess<T>(queue);
}

internal sealed class NetworkedGameEventRegistration<T>(
    INetworkedEventContract<T> contract, IInternedStringIndex strings, INetworkedEntityManager entities, ILogger logger)
    : IGameEventRegistration where T : struct, INetworkedEvent
{
    public GameEventAccess Register(GameEventQueue queue)
        => new NetworkedGameEventAccess<T>(queue, contract, new NetworkSerializationContext(strings, entities, logger, typeof(T).Name));
}

/// <summary>Handlers can inject IGameEvents because building the queue and declarations constructs no handlers.</summary>
internal sealed class GameEventRegistry
{
    private readonly Dictionary<Type, GameEventAccess> _entries = [];

    public GameEventRegistry(GameEventQueue queue, IEnumerable<IGameEventRegistration> registrations)
    {
        foreach (var registration in registrations)
        {
            var entry = registration.Register(queue);
            if (_entries.ContainsKey(entry.EventType))
                throw new InvalidOperationException($"Game event {entry.EventType.FullName} is already registered.");

            _entries.Add(entry.EventType, entry);
        }
    }

    public GameEventAccess<T> Access<T>() where T : struct, IGameEvent
        => _entries.TryGetValue(typeof(T), out var entry)
            ? (GameEventAccess<T>)entry
            : throw new InvalidOperationException($"{typeof(T).Name} is not a game event any walked assembly declares.");

    public void Subscribe(IGameEventTransport transport)
    {
        foreach (var entry in _entries.Values)
            entry.Subscribe(transport);
    }
}

internal interface IGameEventTransport : IHostedService
{
    void Subscribe<T>(NetworkedGameEventAccess<T> access) where T : struct, INetworkedEvent;
    void Publish<T>(NetworkedGameEventAccess<T> access, T gameEvent, EventContext? context) where T : struct, INetworkedEvent;
}
