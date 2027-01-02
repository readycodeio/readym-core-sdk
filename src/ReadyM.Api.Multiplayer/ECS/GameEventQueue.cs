using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;

namespace ReadyM.Api.Multiplayer.ECS;

/// <summary>One FIFO per world. Only the ECS thread enqueues or drains events.</summary>
internal sealed class GameEventQueue(ILogger logger)
{
    private readonly Queue<Action> _order = new();
    private bool _draining;

    /// <summary>
    /// Each coordinator binds once and keeps the returned enqueue method. Values stay in a typed queue.
    /// Only a reference to the same dispatch method enters the shared FIFO for each value.
    /// </summary>
    public Action<T> Bind<T>(Action<T> dispatch) where T : struct
    {
        var items = new Queue<T>();
        Action next = () => dispatch(items.Dequeue());
        return item =>
        {
            items.Enqueue(item);
            _order.Enqueue(next);
        };
    }

    public bool HasWork => _order.Count != 0;

    public void Drain()
    {
        if (_draining)
            return;

        _draining = true;
        try
        {
            while (_order.Count != 0)
            {
                var dispatch = _order.Dequeue();
                try
                {
                    dispatch();
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Game event dispatch failed, continuing with the next event");
                }
            }
        }
        finally
        {
            _draining = false;
        }
    }
}
