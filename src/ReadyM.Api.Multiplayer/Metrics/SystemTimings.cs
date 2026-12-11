using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace ReadyM.Api.Multiplayer.Metrics;

/// <summary>
/// The costliest systems a window at a time, worked out from the running totals a <see cref="ISystemCostSource"/>
/// reads. <see cref="Stop"/> stops the source measuring and forgets the totals the next window would start from.
/// </summary>
/// <remarks>ONE THREAD, the one that updates the systems.</remarks>
/// <param name="source">What each system has cost so far.</param>
/// <param name="named">Systems a window names. The tail is small change, and a list that long is not read.</param>
internal sealed class SystemTimings(ISystemCostSource source, int named)
{
    private readonly List<SystemTotal> _totals = [];
    private readonly Dictionary<object, Reading> _baselines = [];
    private readonly List<SystemSample> _window = [];

    /// <summary>Where each name sits in the window, for the systems that share one.</summary>
    private readonly Dictionary<string, int> _named = [];

    /// <summary>
    /// The costliest systems since the last take, costliest first, as time per update over
    /// <paramref name="updates"/>. The first take after a stop only reads the totals the next is measured from.
    /// Systems that share a name are one entry with their costs added up: one generic system made once for each
    /// component type is one thing to whoever reads the list.
    /// </summary>
    public SystemSample[] Take(int updates)
    {
        _totals.Clear();
        source.Read(_totals);

        _window.Clear();
        _named.Clear();
        foreach (var total in _totals)
            Add(total, updates);
        _window.Sort(static (a, b) => b.MeanMs.CompareTo(a.MeanMs));

        var count = Math.Min(_window.Count, named);
        var samples = new SystemSample[count];
        _window.CopyTo(0, samples, 0, count);
        return samples;
    }

    public void Stop()
    {
        source.Stop();
        _baselines.Clear();
    }

    private void Add(in SystemTotal total, int updates)
    {
        var now = new Reading(total.Ticks, total.Memory);
        var known = _baselines.TryGetValue(total.System, out var last);
        _baselines[total.System] = now;
        if (!known || now.Ticks == last.Ticks)
            return;

        var meanMs = (now.Ticks - last.Ticks) * 1000.0 / Stopwatch.Frequency / updates;
        var allocated = now.Memory - last.Memory;
        if (_named.TryGetValue(total.Name, out var index))
        {
            var same = _window[index];
            _window[index] = new SystemSample(total.Name, same.MeanMs + meanMs, same.AllocatedBytes + allocated);
            return;
        }

        _named[total.Name] = _window.Count;
        _window.Add(new SystemSample(total.Name, meanMs, allocated));
    }

    private readonly struct Reading(long ticks, long memory)
    {
        public readonly long Ticks = ticks;
        public readonly long Memory = memory;
    }
}
