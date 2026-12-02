using System.Diagnostics;

namespace ReadyM.SDK.Services;

/// <summary>The readings <see cref="ResourceMonitor"/> takes before and after an update.</summary>
internal class ResourceProbe
{
    /// <summary>How many timestamps make a second.</summary>
    public virtual long TimestampFrequency => Stopwatch.Frequency;

    public virtual long GetTimestamp() => Stopwatch.GetTimestamp();

    /// <summary>Bytes the calling thread has allocated so far. Always zero on netstandard2.0, which cannot say.</summary>
    public virtual long GetAllocatedBytes() =>
#if NET
        GC.GetAllocatedBytesForCurrentThread();
#else
        0;
#endif
}
