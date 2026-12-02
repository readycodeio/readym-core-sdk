using System.Diagnostics;
using Friflo.Engine.ECS.Systems;

namespace ReadyM.SDK.Services;

/// <summary>What Friflo has counted for one system since it first ran, in the probe's timestamps.</summary>
internal readonly record struct SystemReading(long Ticks, long Bytes, int Calls);

/// <summary>The readings <see cref="ResourceMonitor"/> takes, replaced in tests.</summary>
internal class ResourceProbe
{
    public virtual long TimestampFrequency => Stopwatch.Frequency;

    public virtual long GetTimestamp() => Stopwatch.GetTimestamp();

    /// <summary>Bytes the calling thread has allocated so far. Always zero on netstandard2.0, which cannot say.</summary>
    public virtual long GetAllocatedBytes() =>
#if NET
        GC.GetAllocatedBytesForCurrentThread();
#else
        0;
#endif

    /// <summary>Friflo times a system on the stopwatch, the clock <see cref="GetTimestamp"/> reads.</summary>
    public virtual SystemReading ReadSystem(BaseSystem system)
        => new(system.Perf.SumTicks, system.Perf.SumMemory, system.Perf.UpdateCount);
}
