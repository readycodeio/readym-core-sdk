using Friflo.Engine.ECS.Systems;
using Microsoft.Extensions.Logging;
using ReadyM.SDK.Client.Events;
using ReadyM.SDK.Services;
using ReadyM.SDK.Events;

namespace ReadyM.SDK.Client.Systems;

/// <summary>The [Service]s' updates as a Friflo system: the switch phase, then the updates, as on the server.</summary>
internal sealed class ModSystemUpdates : BaseSystem
{
    private readonly Dictionary<Type, IService> _byType;
    private readonly ServiceSwitchboard _switchboard;
    private readonly ModSystemGate _gate;
    private readonly ILogger _logger;

    /// <summary>The updating services in the order their updates run.</summary>
    private readonly IReadOnlyList<IUpdatingService> _updating;

    private readonly IReadOnlyList<PredictedRaiseRegistry> _predictedRaises;

    private readonly IReadOnlyList<ClientNetworkedEvents> _events;

    private ulong _count;

    /// <summary>What each service's update cost, while the client's metrics want it.</summary>
    internal ServiceTimings Timings { get; }

    /// <exception cref="ServiceOrderException">The update constraints contain a cycle.</exception>
    /// <exception cref="InvalidOperationException">An updating service has no declaration of its update order.</exception>
    public ModSystemUpdates(
        IEnumerable<IService> services,
        IEnumerable<ServiceDeclaration> orders,
        ServiceSwitchboard switchboard,
        ModSystemGate gate,
        IEnumerable<PredictedRaiseRegistry> predictedRaises,
        IEnumerable<INetworkedEvents> networkedEvents,
        ILogger logger)
    {
        var all = services.ToList();
        var orderOf = orders.ToDictionary(declaration => declaration.Service, declaration => declaration.Order);

        _byType = all.ToDictionary(service => service.GetType());
        _switchboard = switchboard;
        _gate = gate;
        _logger = logger;
        Timings = new ServiceTimings(logger);
        _predictedRaises = [.. predictedRaises];
        _events = [.. networkedEvents.OfType<ClientNetworkedEvents>()];

        _updating = ServiceOrdering.Sort(
            all.OfType<IUpdatingService>().ToList(),
            service => service.GetType(),
            service => orderOf.TryGetValue(service.GetType(), out var order)
                ? order
                : throw new InvalidOperationException(
                    $"{service.GetType().FullName} updates but declares no update order; register it through "
                    + "ServiceRegistrationHelper.RegisterUpdating."),
            ServiceOrdering.WarnUnknown(logger));
    }

    public override string Name => "Mod systems";

    protected internal override void OnUpdateGroup()
    {
        if (!_gate.Running)
            return;

        SwitchServices();

        var moment = new UpdateTime(Tick.deltaTime, Tick.time, _count++);

        // Before the mods, so a prediction that timed out is rolled back before any of them reads anything
        foreach (var events in _events)
            events.Now = Tick.time;

        foreach (var predictedRaises in _predictedRaises)
            predictedRaises.RollBackExpired(Tick.time);

        if (Timings.Wanted)
        {
            Timings.UpdateTimed(_updating, in moment);
            return;
        }

        foreach (var service in _updating)
        {
            try
            {
                service.Update(in moment);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Service update {Service}.Update of mod '{Mod}' threw, it is skipped this frame",
                    service.GetType().FullName, service.GetType().Assembly.GetName().Name);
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

    private void Switch(Type type, bool enabled)
    {
        if (!_byType.TryGetValue(type, out var service))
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
                service.GetType().FullName, enabled ? "OnEnabled" : "OnDisabled", service.GetType().Assembly.GetName().Name);
        }
    }
}
