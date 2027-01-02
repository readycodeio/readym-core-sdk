using Microsoft.Extensions.Logging;
using System.Collections.Generic;
using System.Linq;
using ReadyM.Api.ECS.Systems;

namespace ReadyM.Api.Multiplayer.ECS.Systems;

internal class ReceiveSystem(ILogger logger, IEnumerable<GameEventQueue> events) : SchedulerSystemBase(logger)
{
    // The relay and clients without the mod SDK only have the scheduler.
    private readonly GameEventQueue? _events = events.SingleOrDefault();

    protected override void OnUpdateGroup()
    {
        base.OnUpdateGroup();
        _events?.Drain();
    }
}
