using System;
using System.Linq;
using System.Diagnostics;

namespace ReadyM.Api.Multiplayer.Metrics;

/// <summary>
/// How long each of a fixed list of things took to update, added up until taken: the total and the longest single
/// update of each, reported under the mod each belongs to. It is the one place a mod's cost is added up, on the
/// client and on the server alike; what it times is whoever calls <see cref="Add"/>.
/// </summary>
/// <remarks>ONE THREAD, the one that runs the updates.</remarks>
internal sealed class UpdateTimings
{
    private string[] _names = [];
    private string[] _mods = [];
    private long[] _ticks = [];
    private long[] _longest = [];

    // Whether each updated at all: one that took no time on the clock still ran, and is listed
    private bool[] _ran = [];

    /// <summary>Names what is timed from here on, each with the mod it belongs to. Drops what was added up.</summary>
    public void Fit(string[] names, string[] mods)
    {
        _names = names;
        _mods = mods;
        _ticks = new long[names.Length];
        _longest = new long[names.Length];
        _ran = new bool[names.Length];
    }

    /// <summary>One update of the thing at <paramref name="index"/> took this long, in <see cref="Stopwatch"/> ticks.</summary>
    public void Add(int index, long ticks)
    {
        _ticks[index] += ticks;
        _ran[index] = true;
        if (ticks > _longest[index])
            _longest[index] = ticks;
    }

    /// <summary>
    /// Empties the totals: whatever updated, under its mod, as time per update of the loop over
    /// <paramref name="updates"/>. The costliest mod comes first, and in it the costliest of its own.
    /// </summary>
    public ModSample[] Take(int updates)
    {
        var mods = Enumerable.Range(0, _ticks.Length)
            .Where(i => _ran[i])
            .GroupBy(i => _mods[i])
            .Select(mod => new ModSample(
                mod.Key,
                mod.Sum(i => Ms(_ticks[i])) / updates,
                mod.OrderByDescending(i => _ticks[i]).Select(i => new ServiceSample(_names[i], Ms(_ticks[i]) / updates, Ms(_longest[i]))).ToArray()))
            .OrderByDescending(mod => mod.MeanMs)
            .ToArray();

        Clear();
        return mods;
    }

    /// <summary>Forgets what was added up: a part of a window is no measurement.</summary>
    public void Clear()
    {
        Array.Clear(_ticks, 0, _ticks.Length);
        Array.Clear(_longest, 0, _longest.Length);
        Array.Clear(_ran, 0, _ran.Length);
    }

    private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
}
