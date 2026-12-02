using System.Diagnostics;
using Friflo.Engine.ECS.Systems;
using Microsoft.Extensions.Logging;

namespace ReadyM.SDK.Services;

/// <summary>
/// Measures what the update of each mod [Service] costs and, while enabled, logs a table of it every
/// <see cref="Interval"/>, together with Friflo's own numbers for the systems of the same loop.
/// </summary>
/// <remarks>
/// It sees the update loop and nothing else. Not in the table: mod code that runs from a network or RPC
/// handler or from an event outside the update loop, work a mod hands to the native side to run later on the
/// game's own thread, and web pages, which CEF runs in another process.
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

    /// <summary>What Friflo has counted for one system since it first ran, in the stopwatch's ticks.</summary>
    private readonly struct SystemReading(long ticks, long bytes, int calls)
    {
        public long Ticks { get; } = ticks;

        public long Bytes { get; } = bytes;

        public int Calls { get; } = calls;
    }

    private readonly List<(SystemGroup Group, bool Monitored)> _monitoredBefore = [];
    private bool _enabled;
    private IReadOnlyList<IUpdatingService>? _services;
    private SystemGroup? _systems;
    private ServiceCost[] _costs = [];
    private Dictionary<BaseSystem, SystemReading> _baselines = [];
    private long _intervalStart;
    private int _frames;
    private double _deltaSeconds;

    /// <summary>How long one table covers.</summary>
    public TimeSpan Interval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>While false nothing is measured, and the loop updates its services itself.</summary>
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
    /// once the interval is over. <paramref name="systems"/> is the root of the systems the loop runs.
    /// </summary>
    public void UpdateMeasured(IReadOnlyList<IUpdatingService> services, in UpdateTime moment, SystemGroup systems)
    {
        if (!IsMeasuring(services, systems))
            StartMeasuring(services, systems);

        for (var index = 0; index < services.Count; index++)
        {
            var bytesBefore = probe.GetAllocatedBytes();
            var start = probe.GetTimestamp();

            services[index].Update(in moment);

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
            EndInterval(services, systems, now);
    }

    /// <summary>Whether the measuring that is going on is of this loop: these services and these systems.</summary>
    private bool IsMeasuring(IReadOnlyList<IUpdatingService> services, SystemGroup systems)
        => ReferenceEquals(services, _services) && ReferenceEquals(systems, _systems);

    private void StartMeasuring(IReadOnlyList<IUpdatingService> services, SystemGroup systems)
    {
        StopMeasuring();

        _services = services;
        _systems = systems;
        _costs = new ServiceCost[services.Count];

        // Friflo times the children of a group only where this is set, and setting it on a group sets it on every
        // group under it
        RememberMonitoring(systems);
        systems.SetMonitorPerf(true);

        StartInterval(probe.GetTimestamp(), ReadSystems(systems));
    }

    private void StopMeasuring()
    {
        // A parent comes before its children, so what a child had is the last thing written to it
        foreach (var (group, monitored) in _monitoredBefore)
            group.SetMonitorPerf(monitored);

        _monitoredBefore.Clear();
        _services = null;
        _systems = null;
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

    /// <summary>Logs the table of the interval that is over and starts the next one.</summary>
    private void EndInterval(IReadOnlyList<IUpdatingService> services, SystemGroup systems, long now)
    {
        try
        {
            var readings = ReadSystems(systems);

            logger.LogInformation("{Table}", ResourceTable.Format(CreateReport(services, systems, now, readings)));
            StartInterval(now, readings);
        }
        // A table that cannot be written must not end the game's frame, and it would fail again in the next one
        catch (Exception exception)
        {
            Enabled = false;
            logger.LogError(exception, "The resource monitor could not write its table and turned itself off.");
        }
    }

    /// <summary>What Friflo has counted for every system under <paramref name="root"/> since each first ran.</summary>
    private static Dictionary<BaseSystem, SystemReading> ReadSystems(SystemGroup root)
    {
        var readings = new Dictionary<BaseSystem, SystemReading>();
        Read(root);
        return readings;

        void Read(BaseSystem system)
        {
            readings[system] = new SystemReading(system.Perf.SumTicks, system.Perf.SumMemory, system.Perf.UpdateCount);

            if (system is not SystemGroup group)
                return;

            foreach (var child in group.ChildSystems)
                Read(child);
        }
    }

    private ResourceReport CreateReport(
        IReadOnlyList<IUpdatingService> services,
        SystemGroup root,
        long now,
        Dictionary<BaseSystem, SystemReading> readings)
    {
        var serviceTicksPerMillisecond = probe.TimestampFrequency / 1000d;

        // Friflo counts on the stopwatch, whatever the probe reads
        var systemTicksPerMillisecond = Stopwatch.Frequency / 1000d;

        var mods = services
            .Select((service, index) => (Type: service.GetType(), Cost: _costs[index]))
            .GroupBy(service => service.Type.Assembly.GetName().Name ?? "(unnamed assembly)")
            .Select(mod => new ResourceReport.Mod(
                mod.Key,
                mod
                    .Select(service => new ResourceReport.Cost(
                        service.Type.Name,
                        service.Cost.Calls,
                        service.Cost.Ticks / serviceTicksPerMillisecond,
                        service.Cost.Bytes,
                        service.Cost.MaxTicks / serviceTicksPerMillisecond))
                    .OrderByDescending(service => service.Milliseconds)
                    .ToList()))
            .OrderByDescending(mod => mod.Milliseconds)
            .ToList();

        // A system that joined during the interval has no reading to count from, so it shows from the next table on
        var systems = readings
            .Where(system => system.Key is not SystemGroup && _baselines.ContainsKey(system.Key))
            .Select(system => CalculateCost(system.Key, _baselines[system.Key], system.Value, systemTicksPerMillisecond))
            .Where(system => system.Calls > 0)
            .OrderByDescending(system => system.Milliseconds)
            .ToList();

        return new ResourceReport(
            (now - _intervalStart) / (double)probe.TimestampFrequency,
            _frames,
            _deltaSeconds,
            mods,
            systems,
            CalculateCost(root, _baselines[root], readings[root], systemTicksPerMillisecond));
    }

    /// <summary>What a system cost between two readings of it.</summary>
    private static ResourceReport.Cost CalculateCost(
        BaseSystem system,
        SystemReading baseline,
        SystemReading reading,
        double ticksPerMillisecond)
        => new(
            GetDisplayName(system),
            reading.Calls - baseline.Calls,
            (reading.Ticks - baseline.Ticks) / ticksPerMillisecond,
            reading.Bytes - baseline.Bytes);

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
