using System.Collections.Generic;

namespace ReadyM.Api.Multiplayer.Metrics;

/// <summary>What each system has cost so far, for <see cref="SystemTimings"/>: the ECS's own totals, or a test's.</summary>
/// <remarks>ONE THREAD, the one that updates the systems.</remarks>
internal interface ISystemCostSource
{
    /// <summary>Adds every system's running totals to <paramref name="into"/>, and has the systems measured from here on.</summary>
    void Read(List<SystemTotal> into);

    /// <summary>Stops the measuring <see cref="Read"/> started, putting back what was there before.</summary>
    void Stop();
}

/// <summary>One system's running totals: the time it took in <see cref="System.Diagnostics.Stopwatch"/> ticks, and the bytes it allocated.</summary>
/// <param name="system">What tells this system apart from another of the same name.</param>
/// <param name="name">The name the breakdown lists it under.</param>
/// <param name="ticks">Its total time.</param>
/// <param name="memory">Its total allocations.</param>
internal readonly struct SystemTotal(object system, string name, long ticks, long memory)
{
    public readonly object System = system;
    public readonly string Name = name;
    public readonly long Ticks = ticks;
    public readonly long Memory = memory;
}
