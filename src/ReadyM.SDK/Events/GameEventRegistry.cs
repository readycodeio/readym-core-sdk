using ReadyM.Api.DI;

namespace ReadyM.SDK.Events;

/// <summary>One coordinator per event type, shared by every mod on this host.</summary>
internal interface IGameEventCoordinator
{
    Type EventType { get; }
}

internal interface IClientGameEventCoordinator<T> : IGameEventCoordinator where T : struct, IGameEvent
{
    INetworkedEventRaise Raise(T gameEvent, double now);
}

/// <summary>
/// Handlers can inject IGameEvents, so building the raiser must not construct any coordinators.
/// The host binds the complete table once before starting mod services.
/// </summary>
internal sealed class GameEventRoutes
{
    private IReadOnlyDictionary<Type, IGameEventCoordinator>? _routes;

    public void Bind(IEnumerable<IGameEventCoordinator> coordinators)
        => _routes ??= coordinators.ToDictionary(coordinator => coordinator.EventType);

    public IGameEventCoordinator For<T>() where T : struct, IGameEvent
        => _routes is null
            ? throw new InvalidOperationException($"Cannot raise {typeof(T).Name} before game events start.")
            : _routes.TryGetValue(typeof(T), out var coordinator)
                ? coordinator
                : throw new InvalidOperationException($"{typeof(T).Name} is not a game event any walked assembly declares.");
}

internal sealed class GameEventStartup(GameEventRoutes routes, IEnumerable<IGameEventCoordinator> coordinators) : IHostedService
{
    public void OnScopeStart() => routes.Bind(coordinators);

    public void Dispose() { }
}
