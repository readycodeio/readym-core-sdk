using Microsoft.Extensions.Logging;
using ReadyM.Api.Multiplayer.RPC;
using ReadyM.Api.Multiplayer.Serialization;

namespace ReadyM.SDK.Events;

/// <summary>One FIFO per world. Only the ECS thread enqueues or drains events.</summary>
internal sealed class GameEventQueue(ILogger logger, RpcSide side)
{
    private readonly Queue<GameEventAccess> _order = new();
    private bool _draining;

    public RpcSide Side => side;

    public void Enqueue(GameEventAccess entry) => _order.Enqueue(entry);

    public void Drain(GameEventCoordinator coordinator)
    {
        if (_draining)
            return;

        _draining = true;
        try
        {
            while (_order.Count != 0)
            {
                var entry = _order.Dequeue();
                try
                {
                    entry.DispatchNext(coordinator);
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Game event dispatch failed for {Event}, continuing with the next event", entry.EventType);
                }
            }
        }
        finally
        {
            _draining = false;
        }
    }
}

internal abstract class GameEventAccess
{
    internal abstract Type EventType { get; }
    internal abstract void DispatchNext(GameEventCoordinator coordinator);
    internal virtual void Subscribe(IGameEventTransport transport) { }
}

/// <summary>Each queued value has one reference to this access in the world's arrival order.</summary>
internal class GameEventAccess<T>(GameEventQueue queue) : GameEventAccess where T : struct, IGameEvent
{
    private readonly Queue<(T Event, EventContext? Context)> _values = new();

    internal override Type EventType => typeof(T);
    public virtual INetworkedEventContract<T>? Contract => null;

    // An outgoing client message has no handler context until the server answers.
    public void Enqueue(T gameEvent, EventContext? context)
    {
        _values.Enqueue((gameEvent, context));
        queue.Enqueue(this);
    }

    internal override void DispatchNext(GameEventCoordinator coordinator)
    {
        var item = _values.Dequeue();
        coordinator.Dispatch(this, item.Event, item.Context);
    }

    internal virtual void Publish(IGameEventTransport? transport, T gameEvent, EventContext? context) { }
}

internal sealed class NetworkedGameEventAccess<T>(
    GameEventQueue queue, INetworkedEventContract<T> contract, NetworkSerializationContext serialization)
    : GameEventAccess<T>(queue) where T : struct, INetworkedEvent
{
    public override INetworkedEventContract<T> Contract => contract;
    public readonly NetworkSerializationContext Serialization = serialization;

    internal override void Subscribe(IGameEventTransport transport) => transport.Subscribe(this);

    internal override void Publish(IGameEventTransport? transport, T gameEvent, EventContext? context)
        => (transport ?? throw new InvalidOperationException($"Missing transport for {typeof(T).Name}."))
            .Publish(this, gameEvent, context);
}
