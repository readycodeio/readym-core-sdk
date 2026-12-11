using System;
namespace ReadyM.Api.Multiplayer.Metrics;

/// <summary>
/// One .NET runtime's garbage collector counters at a moment, as running totals. Whoever holds the runtime reads
/// them, since the calls that do are not in every framework this assembly is built for.
/// </summary>
internal readonly struct RuntimeReading(long heapBytes, long allocatedBytes, long gcPauseTicks, int gen0Collections, int gen1Collections, int gen2Collections)
{
    public long HeapBytes { get; } = heapBytes;
    public long AllocatedBytes { get; } = allocatedBytes;

    /// <summary>In <see cref="TimeSpan"/> ticks.</summary>
    public long GcPauseTicks { get; } = gcPauseTicks;
    public int Gen0Collections { get; } = gen0Collections;
    public int Gen1Collections { get; } = gen1Collections;
    public int Gen2Collections { get; } = gen2Collections;

    /// <summary>What the runtime did between <paramref name="earlier"/> and this reading. The heap is as it is now.</summary>
    public RuntimeUse Since(RuntimeReading earlier) => new(
        HeapBytes,
        AllocatedBytes - earlier.AllocatedBytes,
        (GcPauseTicks - earlier.GcPauseTicks) / (double)TimeSpan.TicksPerMillisecond,
        Gen0Collections - earlier.Gen0Collections,
        Gen1Collections - earlier.Gen1Collections,
        Gen2Collections - earlier.Gen2Collections);
}

/// <summary>What one runtime did during a window.</summary>
internal readonly struct RuntimeUse(long heapBytes, long allocatedBytes, double gcPauseMs, int gen0Collections, int gen1Collections, int gen2Collections)
{
    public long HeapBytes { get; } = heapBytes;

    /// <summary>Bytes allocated during the window, collected since or not.</summary>
    public long AllocatedBytes { get; } = allocatedBytes;

    /// <summary>How long the garbage collector held the runtime's threads during the window.</summary>
    public double GcPauseMs { get; } = gcPauseMs;
    public int Gen0Collections { get; } = gen0Collections;
    public int Gen1Collections { get; } = gen1Collections;
    public int Gen2Collections { get; } = gen2Collections;
}
