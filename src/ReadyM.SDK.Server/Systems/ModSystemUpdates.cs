using System.Diagnostics;
using Microsoft.Extensions.Logging;
using ReadyM.Relay.Server.Sdk.Interop;
using ReadyM.SDK.Services;
using ReadyM.Relay.Server.Sdk.Ecs.Systems;

namespace ReadyM.SDK.Server.Systems;

/// <summary>
/// The one central per-frame service system, before any mod's system: the switch phase first, then the updates of the
/// [Service]s that declared one. Built with the other mod systems when the BindModTickSystems step resolves
/// ModTickSystems, which builds every [Service].
/// </summary>
/// <remarks>Game thread: OnUpdate runs on the ECS loop's thread.</remarks>
internal sealed class ModSystemUpdates : ModSystemBase
{
    private readonly ServiceSchedule _schedule;
    private readonly ServiceSwitchboard _switchboard;
    private readonly ILogger _logger;

    private ulong _count;

    /// <summary>Posts to this managed mod side's board, which the server reads.</summary>
    private readonly WatchedServiceUpdates _updates;

    /// <exception cref="InvalidOperationException">An updating service has no declaration of its update order.</exception>
    public ModSystemUpdates(
        IEnumerable<IService> services,
        IEnumerable<ServiceDeclaration> orders,
        ServiceSwitchboard switchboard,
        ServiceSchedule schedule,
        ModTimingsBoard timings,
        ILogger logger)
    {
        _updates = new WatchedServiceUpdates(timings, logger);

        _schedule = schedule;
        _switchboard = switchboard;
        _logger = logger;
        schedule.Bind(services, orders);
    }

    protected override void OnUpdate(UpdateTick tick)
    {
        var updating = _schedule.BeginTick();
        SwitchServices();

        var moment = new UpdateTime(tick.DeltaTime, tick.Time, _count++);

        // A switched-off service's own Update returns at once
        _updates.Update(updating, in moment, Stopwatch.GetTimestamp());
    }

    // Enables, then disables. Each pass drains: an OnEnabled that enables another service runs it in this pass. An
    // OnEnabled that disables lands in this frame's disable pass. An OnDisabled that enables waits for the next frame.
    private void SwitchServices()
    {
        while (_switchboard.TryTakeEnable(out var type))
            Switch(type, true);

        // Requests made from here on wait for the next frame, so the enables an OnDisabled asks for are not taken now
        while (_switchboard.TryTakeDisable(out var type))
            Switch(type, false);
    }

    private void Switch(ServiceKey type, bool enabled)
    {
        if (_schedule.Find(type) is not { } service)
        {
            _logger.LogWarning("{Service} is not a [Service] of these mods, so switching it was dropped.", type.Name);
            return;
        }

        service.Switch.Set(enabled);

        try
        {
            service.Switched(enabled);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Service switch {Service}.{Method} of mod '{Mod}' threw, the switch has moved all the same",
                ServiceKey.Of(service).FullName, enabled ? "OnEnabled" : "OnDisabled", ServiceKey.Of(service).Mod);
        }
    }
}
