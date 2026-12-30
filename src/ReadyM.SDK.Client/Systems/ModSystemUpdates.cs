using Friflo.Engine.ECS.Systems;
using Microsoft.Extensions.Logging;
using ReadyM.SDK.Client.Events;
using ReadyM.SDK.Services;
using ReadyM.SDK.Events;

namespace ReadyM.SDK.Client.Systems;

/// <summary>The [Service]s' updates as a Friflo system: the switch phase, then the updates, as on the server.</summary>
internal sealed class ModSystemUpdates : BaseSystem
{
    private readonly ServiceSchedule _schedule;
    private readonly ServiceSwitchboard _switchboard;
    private readonly ModSystemGate _gate;
    private readonly ILogger _logger;

    private readonly IReadOnlyList<PredictedRaiseRegistry> _predictedRaises;

    private readonly IReadOnlyList<ClientGameEvents> _events;

    private ulong _count;

    /// <summary>What each service's update cost, while the client's metrics want it.</summary>
    internal ServiceTimings Timings { get; }

    /// <exception cref="InvalidOperationException">An updating service has no declaration of its update order.</exception>
    public ModSystemUpdates(
        IEnumerable<IService> services,
        IEnumerable<ServiceDeclaration> orders,
        ServiceSwitchboard switchboard,
        ServiceSchedule schedule,
        ModSystemGate gate,
        IEnumerable<PredictedRaiseRegistry> predictedRaises,
        IEnumerable<IGameEvents> gameEvents,
        ILogger logger)
    {
        _schedule = schedule;
        schedule.Bind(services, orders);
        _switchboard = switchboard;
        _gate = gate;
        _logger = logger;
        Timings = new ServiceTimings(logger);
        _predictedRaises = [.. predictedRaises];
        _events = [.. gameEvents.OfType<ClientGameEvents>()];
    }

    public override string Name => "Mod systems";

    protected internal override void OnUpdateGroup()
    {
        if (!_gate.Running)
            return;

        var updating = _schedule.BeginTick();
        SwitchServices();

        var moment = new UpdateTime(Tick.deltaTime, Tick.time, _count++);

        // Before the mods, so a prediction that timed out is rolled back before any of them reads anything
        foreach (var events in _events)
            events.Now = Tick.time;

        foreach (var predictedRaises in _predictedRaises)
            predictedRaises.RollBackExpired(Tick.time);

        if (Timings.Wanted)
        {
            Timings.UpdateTimed(updating, in moment);
            return;
        }

        foreach (var service in updating)
        {
            try
            {
                service.Update(in moment);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Service update {Service}.Update of mod '{Mod}' threw, it is skipped this frame",
                    ServiceKey.Of(service).FullName, ServiceKey.Of(service).Mod);
            }
        }
    }

    // Applies the requested enables and then the requested disables, each pass draining what its own switches request.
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
