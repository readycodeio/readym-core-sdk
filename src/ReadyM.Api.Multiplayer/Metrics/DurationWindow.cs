using System;
using System.Diagnostics;

namespace ReadyM.Api.Multiplayer.Metrics;

/// <summary>What a <see cref="DurationWindow"/> held when it was taken. Zeroes when it held nothing.</summary>
internal readonly struct DurationSummary(int count, long sumTicks, double meanMs, double p99Ms, double maxMs)
{
    public int Count { get; } = count;

    /// <summary>All of them added up, in <see cref="Stopwatch"/> ticks.</summary>
    public long SumTicks { get; } = sumTicks;
    public double MeanMs { get; } = meanMs;

    /// <summary>The duration 99 of 100 stayed under, by nearest rank.</summary>
    public double P99Ms { get; } = p99Ms;
    public double MaxMs { get; } = maxMs;
}

/// <summary>
/// The durations of one window: a frame's worth of work costs it an array write and a few additions, and taking it
/// sorts what it kept. Past its capacity a duration still counts toward the mean and the maximum.
/// </summary>
/// <remarks>ONE THREAD.</remarks>
internal sealed class DurationWindow(int capacity)
{
    private readonly long[] _ticks = new long[capacity];
    private int _count;
    private long _sum;
    private long _max;

    public int Count => _count;

    /// <summary>In <see cref="Stopwatch"/> ticks.</summary>
    public void Add(long ticks)
    {
        if (_count < _ticks.Length)
            _ticks[_count] = ticks;
        _count++;
        _sum += ticks;
        if (ticks > _max)
            _max = ticks;
    }

    /// <summary>Empties the window.</summary>
    public DurationSummary Take()
    {
        if (_count == 0)
            return default;

        var kept = Math.Min(_count, _ticks.Length);
        Array.Sort(_ticks, 0, kept);
        var summary = new DurationSummary(_count, _sum, Ms(_sum) / _count, Ms(_ticks[(int)Math.Ceiling(0.99 * kept) - 1]), Ms(_max));

        _count = 0;
        _sum = 0;
        _max = 0;
        return summary;
    }

    private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
}
