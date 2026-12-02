namespace ReadyM.SDK.Services;

/// <summary>
/// What <see cref="ResourceMonitor"/> measured over one interval. <see cref="ResourceTable"/> writes it out.
/// </summary>
internal sealed class ResourceReport(
    double seconds,
    int frames,
    double deltaSeconds,
    IReadOnlyList<ResourceReport.Mod> mods,
    IReadOnlyList<ResourceReport.Cost> systems,
    ResourceReport.Cost wholeUpdate)
{
    /// <summary>How long the interval took.</summary>
    public double Seconds { get; } = seconds;

    /// <summary>How many updates of the loop the interval saw. At least one.</summary>
    public int Frames { get; } = frames;

    /// <summary>The frame deltas of those updates, added up.</summary>
    public double DeltaSeconds { get; } = deltaSeconds;

    /// <summary>The mods whose services the loop updates, the most expensive first.</summary>
    public IReadOnlyList<Mod> Mods { get; } = mods;

    /// <summary>Every system that ran in the interval, the most expensive first. Groups are not among them.</summary>
    public IReadOnlyList<Cost> Systems { get; } = systems;

    /// <summary>The root of the systems, so everything the loop ran, the mod services included.</summary>
    public Cost WholeUpdate { get; } = wholeUpdate;

    /// <summary>What the updates of one service or one system cost over the interval.</summary>
    internal readonly struct Cost(string name, int calls, double milliseconds, long bytes, double? maxMilliseconds = null)
    {
        public string Name { get; } = name;

        public int Calls { get; } = calls;

        public double Milliseconds { get; } = milliseconds;

        public long Bytes { get; } = bytes;

        /// <summary>The most expensive single update, where that was measured.</summary>
        public double? MaxMilliseconds { get; } = maxMilliseconds;
    }

    /// <summary>The services of one mod, the most expensive first, and what they cost together.</summary>
    internal sealed class Mod(string name, IReadOnlyList<Cost> services)
    {
        public string Name { get; } = name;

        public IReadOnlyList<Cost> Services { get; } = services;

        public double Milliseconds { get; } = services.Sum(service => service.Milliseconds);

        public long Bytes { get; } = services.Sum(service => service.Bytes);
    }
}
