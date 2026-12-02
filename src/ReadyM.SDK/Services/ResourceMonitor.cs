using Friflo.Engine.ECS.Systems;
using Microsoft.Extensions.Logging;

namespace ReadyM.SDK.Services;

/// <summary>
/// Measures what the update of each mod [Service] costs and, while enabled, logs a table of it every
/// <see cref="Interval"/>, with Friflo's own numbers for the systems of the same loop.
/// </summary>
/// <remarks>
/// It sees the update loop and nothing else: not what a mod runs from a network handler or an event outside it.
/// <para>Used only from the thread that runs the updates.</para>
/// </remarks>
internal sealed class ResourceMonitor(ILogger logger, ResourceProbe probe)
{
    /// <summary>What the updates of one service cost since the interval started, in the probe's timestamps.</summary>
    private struct ServiceCost
    {
        public long Ticks;
        public long MaxTicks;
        public long Bytes;
        public int Calls;
    }

    private readonly List<(SystemGroup Group, bool Monitored)> _monitoredBefore = [];
    private bool _enabled;
    private IReadOnlyList<IUpdatingService>? _services;
    private BaseSystem? _caller;
    private SystemRoot? _root;
    private ServiceCost[] _costs = [];
    private Dictionary<BaseSystem, SystemReading> _baselines = [];
    private long _intervalStart;
    private int _frames;
    private double _deltaSeconds;

    public TimeSpan Interval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>While false nothing is measured.</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            _enabled = value;

            if (!value)
                StopMeasuring();
        }
    }

    /// <summary>
    /// Updates the services in order, as the loop does without the monitor, timing each one, and logs the table
    /// once the interval is over. <paramref name="caller"/> is the system that updates them.
    /// </summary>
    public void UpdateMeasured(IReadOnlyList<IUpdatingService> services, in UpdateTime moment, BaseSystem caller)
    {
        if (!ReferenceEquals(services, _services) || !ReferenceEquals(caller, _caller))
            StartMeasuring(services, caller);

        for (var index = 0; index < services.Count; index++)
        {
            var service = services[index];

            // Its update would return at once: a call counted would be noise
            if (!service.Switch.On)
                continue;

            var bytesBefore = probe.GetAllocatedBytes();
            var start = probe.GetTimestamp();

            service.Update(in moment);

            var ticks = probe.GetTimestamp() - start;
            ref var cost = ref _costs[index];
            cost.Bytes += probe.GetAllocatedBytes() - bytesBefore;
            cost.Ticks += ticks;
            cost.MaxTicks = Math.Max(cost.MaxTicks, ticks);
            cost.Calls++;
        }

        _frames++;
        _deltaSeconds += moment.DeltaTime;

        var now = probe.GetTimestamp();

        if (now - _intervalStart >= Interval.TotalSeconds * probe.TimestampFrequency)
            EndInterval(services, now);
    }

    /// <summary>
    /// Drops the interval going on, its table unwritten, and puts Friflo's timing back as it was. The next
    /// <see cref="UpdateMeasured"/> starts anew.
    /// </summary>
    public void StopMeasuring()
    {
        // A parent comes before its children, so what a child had is the last thing written to it
        foreach (var (group, monitored) in _monitoredBefore)
            group.SetMonitorPerf(monitored);

        _monitoredBefore.Clear();
        _services = null;
        _caller = null;
        _root = null;
    }

    private void StartMeasuring(IReadOnlyList<IUpdatingService> services, BaseSystem caller)
    {
        StopMeasuring();

        _services = services;
        _caller = caller;
        _root = caller.SystemRoot
            ?? throw new InvalidOperationException($"The system that updates the services, {caller.Name}, is in no system root.");
        _costs = new ServiceCost[services.Count];

        // Friflo times the children of a group only where this is set, and setting it on a group sets it on every
        // group under it
        RememberMonitoring(_root);
        _root.SetMonitorPerf(true);

        StartInterval(probe.GetTimestamp(), ReadSystems(_root));
    }

    private void RememberMonitoring(SystemGroup group)
    {
        _monitoredBefore.Add((group, group.MonitorPerf));

        foreach (var child in group.ChildSystems)
        {
            if (child is SystemGroup childGroup)
                RememberMonitoring(childGroup);
        }
    }

    private void StartInterval(long now, Dictionary<BaseSystem, SystemReading> readings)
    {
        Array.Clear(_costs, 0, _costs.Length);
        _baselines = readings;
        _intervalStart = now;
        _frames = 0;
        _deltaSeconds = 0;
    }

    private void EndInterval(IReadOnlyList<IUpdatingService> services, long now)
    {
        var bytesBefore = probe.GetAllocatedBytes();

        try
        {
            var readings = ReadSystems(_root!);

            logger.LogInformation("{Table}", ResourceTable.Format(CreateReport(services, now, readings)));
            StartInterval(now, readings);

            // Friflo counts the making and writing of the table under the caller and every group over it once the
            // caller returns, so in the next interval, which leaves it out
            LeaveOut(probe.GetTimestamp() - now, probe.GetAllocatedBytes() - bytesBefore);
        }
        // A table that cannot be written must not end the game's frame, and it would fail again in the next one
        catch (Exception exception)
        {
            Enabled = false;
            logger.LogError(exception, "The resource monitor could not write its table and turned itself off.");
        }
    }

    private void LeaveOut(long ticks, long bytes)
    {
        for (BaseSystem? system = _caller; system is not null; system = system.ParentGroup)
        {
            if (_baselines.TryGetValue(system, out var baseline))
                _baselines[system] = baseline with { Ticks = baseline.Ticks + ticks, Bytes = baseline.Bytes + bytes };
        }
    }

    /// <summary>What Friflo has counted for every system under <paramref name="root"/> since each first ran.</summary>
    private Dictionary<BaseSystem, SystemReading> ReadSystems(SystemGroup root)
    {
        var readings = new Dictionary<BaseSystem, SystemReading>();
        Read(root);
        return readings;

        void Read(BaseSystem system)
        {
            readings[system] = probe.ReadSystem(system);

            if (system is not SystemGroup group)
                return;

            foreach (var child in group.ChildSystems)
                Read(child);
        }
    }

    private ResourceReport CreateReport(
        IReadOnlyList<IUpdatingService> services,
        long now,
        Dictionary<BaseSystem, SystemReading> readings)
    {
        var ticksPerMillisecond = probe.TimestampFrequency / 1000d;

        var mods = services
            .Select((service, index) => (Type: service.GetType(), Cost: _costs[index]))
            .GroupBy(service => service.Type.Assembly.GetName().Name ?? "(unnamed assembly)")
            .Select(mod => new ResourceReport.Mod(
                mod.Key,
                mod
                    .Select(service => new ResourceReport.Cost(
                        service.Type.Name,
                        service.Cost.Calls,
                        service.Cost.Ticks / ticksPerMillisecond,
                        service.Cost.Bytes,
                        service.Cost.MaxTicks / ticksPerMillisecond))
                    .OrderByDescending(service => service.Milliseconds)
                    .ToList()))
            .OrderByDescending(mod => mod.Milliseconds)
            .ToList();

        var systems = new List<ResourceReport.Cost>();

        foreach (var pair in readings)
        {
            // A system that joined during the interval has no reading to count from, so it shows from the next table on
            if (pair.Key is SystemGroup || !_baselines.TryGetValue(pair.Key, out var baseline) || pair.Value.Calls == baseline.Calls)
                continue;

            systems.Add(new ResourceReport.Cost(
                GetDisplayName(pair.Key),
                pair.Value.Calls - baseline.Calls,
                (pair.Value.Ticks - baseline.Ticks) / ticksPerMillisecond,
                pair.Value.Bytes - baseline.Bytes));
        }

        var whole = readings[_root!];
        var wholeBefore = _baselines[_root!];

        return new ResourceReport(
            (now - _intervalStart) / (double)probe.TimestampFrequency,
            _frames,
            _deltaSeconds,
            mods,
            systems.OrderByDescending(system => system.Milliseconds).ToList(),
            new ResourceReport.Total((whole.Ticks - wholeBefore.Ticks) / ticksPerMillisecond, whole.Bytes - wholeBefore.Bytes));
    }

    /// <summary>
    /// A system's name, and for a generic one that did not name itself its type arguments too, which is all that
    /// tells two of them apart.
    /// </summary>
    private static string GetDisplayName(BaseSystem system)
    {
        var type = system.GetType();

        if (!type.IsGenericType || system.Name != type.Name)
            return system.Name;

        // A type nested in a generic one is generic by its parent's arguments and has no arity in its own name
        var arity = type.Name.IndexOf('`');
        var name = arity < 0 ? type.Name : type.Name.Substring(0, arity);

        return $"{name}<{string.Join(", ", type.GetGenericArguments().Select(argument => argument.Name))}>";
    }
}
