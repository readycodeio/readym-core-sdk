using System;
using System.Collections.Generic;
using System.Diagnostics;
using Friflo.Engine.ECS.Systems;

namespace ReadyM.Api.Multiplayer.Metrics;

/// <summary>
/// What the ECS systems under a root cost, from the totals the ECS keeps for each when its group's timing is on.
/// Taking a window switches that timing on everywhere; <see cref="Stop"/> puts every group back as it was.
/// </summary>
/// <remarks>ONE THREAD, the one that updates the root.</remarks>
/// <param name="named">Systems a window names. The tail is small change, and a list that long is not read.</param>
/// <param name="skip">True for a system to leave out, such as one whose cost is reported some other way.</param>
internal sealed class SystemTimings(SystemRoot root, int named, Func<BaseSystem, bool> skip)
{
    private readonly Dictionary<BaseSystem, Reading> _baselines = [];
    private readonly List<SystemSample> _window = [];

    /// <summary>Where each name sits in the window, for the systems that share one.</summary>
    private readonly Dictionary<string, int> _named = [];

    /// <summary>Each group's own timing switch as it was before all were on, a parent before its children.</summary>
    private readonly List<(SystemGroup Group, bool Monitored)> _monitoredBefore = [];
    private readonly HashSet<SystemGroup> _monitored = [];

    /// <summary>
    /// The costliest systems since the last take, costliest first, as time per update over
    /// <paramref name="updates"/>. The first take after a stop only reads the totals the next is measured from.
    /// Systems that share a name are one entry with their costs added up: one generic system made once for each
    /// component type is one thing to whoever reads the list.
    /// </summary>
    public SystemSample[] Take(int updates)
    {
        // Every time, because a group added since would otherwise go untimed. It only sets a flag on each group.
        Remember(root);
        root.SetMonitorPerf(true);

        _window.Clear();
        _named.Clear();
        Add(root, updates);
        _window.Sort(static (a, b) => b.MeanMs.CompareTo(a.MeanMs));

        var count = Math.Min(_window.Count, named);
        var samples = new SystemSample[count];
        _window.CopyTo(0, samples, 0, count);
        return samples;
    }

    /// <summary>
    /// Timing is the ECS's own switch and was somebody's choice before this. Setting a group sets every group under
    /// it, so a child is put back after its parent, to what the child itself had.
    /// </summary>
    public void Stop()
    {
        foreach (var (group, monitored) in _monitoredBefore)
            group.SetMonitorPerf(monitored);

        _monitoredBefore.Clear();
        _monitored.Clear();
        _baselines.Clear();
    }

    private void Remember(SystemGroup group)
    {
        if (_monitored.Add(group))
            _monitoredBefore.Add((group, group.MonitorPerf));

        foreach (var system in group.ChildSystems)
        {
            if (system is SystemGroup child)
                Remember(child);
        }
    }

    private void Add(SystemGroup group, int updates)
    {
        foreach (var system in group.ChildSystems)
        {
            if (system is SystemGroup child)
            {
                Add(child, updates);
                continue;
            }

            if (skip(system))
                continue;

            ref readonly var perf = ref system.Perf;
            var now = new Reading(perf.SumTicks, perf.SumMemory);
            var known = _baselines.TryGetValue(system, out var last);
            _baselines[system] = now;
            if (!known || now.Ticks == last.Ticks)
                continue;

            var name = system.Name;
            var meanMs = (now.Ticks - last.Ticks) * 1000.0 / Stopwatch.Frequency / updates;
            var allocated = now.Memory - last.Memory;
            if (_named.TryGetValue(name, out var index))
            {
                var same = _window[index];
                _window[index] = new SystemSample(name, same.MeanMs + meanMs, same.AllocatedBytes + allocated);
                continue;
            }

            _named[name] = _window.Count;
            _window.Add(new SystemSample(name, meanMs, allocated));
        }
    }

    private readonly struct Reading(long ticks, long memory)
    {
        public readonly long Ticks = ticks;
        public readonly long Memory = memory;
    }
}
