using System.Diagnostics;
using Microsoft.Extensions.Logging;
using ReadyM.Relay.Server.Sdk.Interop;
using ReadyM.SDK.Services;
using ReadyM.Relay.Server.Sdk.Ecs.Systems;

namespace ReadyM.SDK.Server.Systems;

/// <summary>
/// Wraps the [Service]s that declared an update into a Friflo system. Built by the driver's
/// RegisterSystemTickCallbacksFixMe, in Bind step 5, with the other mod systems.
/// </summary>
internal sealed class ModSystemUpdates : ModSystemBase
{
    /// <summary>The updating services in the order their updates run.</summary>
    private readonly IReadOnlyList<IUpdatingService> _updating;

    private ulong _count;

    /// <summary>The mods' runtime has one board, which the server reads.</summary>
    private readonly WatchedServiceUpdates _updates = new(ModTimingsBoard.Shared);

    /// <exception cref="ServiceOrderException">The update constraints contain a cycle, which fails Bind.</exception>
    public ModSystemUpdates(IEnumerable<IUpdatingService> services, IEnumerable<ServiceDeclaration> declarations, ILogger logger)
    {
        var orders = declarations.ToDictionary(declaration => declaration.Service, declaration => declaration.Order);

        _updating = ServiceOrdering.Sort(
            services.ToList(),
            service => service.GetType(),
            service => orders[service.GetType()],
            (named, by) => logger.LogWarning(
                "{Service} orders its update against {Named}, which updates nothing here, so the "
                + "constraint is ignored. The mod declaring it is probably not installed.",
                by.Name, named.Name));
    }

    protected override void OnUpdate(UpdateTick tick)
    {
        var moment = new UpdateTime(tick.DeltaTime, tick.Time, _count++);

        _updates.Update(_updating, in moment, Stopwatch.GetTimestamp());
    }
}
