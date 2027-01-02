using ReadyM.Api.Idents;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Events;
using ReadyM.SDK.Server.Entities;

namespace ReadyM.SDK.Server.Events;

/// <summary>Checks server raises synchronously and queues them in the resolved dimension.</summary>
internal sealed class ServerGameEvents(GameEventRegistry registry, IEntityApi entityApi, ServerEventScopes scopes)
#pragma warning disable CS0618 // A mod may still ask for them by the former names
    : IServerGameEvents, IServerNetworkedEvents
#pragma warning restore CS0618
{
    public void Raise<T>(T gameEvent) where T : struct, IGameEvent
        => RaiseAs(PlayerId.Server, gameEvent);

    public void RaiseAs<T>(PlayerId origin, T gameEvent) where T : struct, IGameEvent
        => Enqueue(gameEvent, origin, null);

    public void RaiseIn<T>(DimensionId dimension, T gameEvent) where T : struct, IGameEvent
        => Enqueue(gameEvent, PlayerId.Server, dimension);

    private void Enqueue<T>(T gameEvent, PlayerId origin, DimensionId? dimension) where T : struct, IGameEvent
    {
        if (!IsOnWorldThread())
            throw new EventRaisedOffEcsThreadException(typeof(T));

        var access = registry.Access<T>();
        var resolved = dimension ?? DimensionId.Main;
        if (access.Contract is { } contract)
        {
            var subject = contract.Subject(in gameEvent) is { } entity ? scopes.DimensionOf(entity) : (DimensionId?)null;
            if (dimension is { } requested)
            {
                if (subject.HasValue && subject.Value != requested)
                    throw new ArgumentException(
                        $"{typeof(T).Name} was raised in {requested}, but its subject is in {subject}.", nameof(dimension));

                if (contract.TryArea(in gameEvent, out var area) && area.Dimension != requested
                    || contract.TryCell(in gameEvent, out var cell) && cell.Dimension != requested)
                    throw new ArgumentException(
                        $"{typeof(T).Name} was raised in {requested}, but names a place in another dimension.", nameof(dimension));
            }
            else
            {
                resolved = subject ?? (contract.TryArea(in gameEvent, out var area) ? area.Dimension
                    : contract.TryCell(in gameEvent, out var cell) ? cell.Dimension : DimensionId.Main);
            }
        }

        access.Enqueue(gameEvent, new EventContext(origin, false, new EventCancellation(), resolved)
        {
            OriginConnection = origin == PlayerId.Server || access.Contract is null ? 0 : scopes.ConnectionOf(origin),
        });
    }

    private bool IsOnWorldThread()
        => entityApi is ModServerEntityApi server
            ? server.IsOnWorldThread
            : throw new InvalidOperationException(
                $"{entityApi.GetType().Name} cannot tell which thread the world runs on.");
}
