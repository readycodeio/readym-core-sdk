namespace ReadyM.SDK.Services;

/// <summary>
/// What <see cref="ResourceMonitor"/> measured over one interval of at least one frame. The mods and the systems come
/// the most expensive first; the systems leave out groups, and the whole update is the root of them, so everything
/// the loop ran. <see cref="ResourceTable"/> writes it out.
/// </summary>
internal sealed record ResourceReport(
    double Seconds,
    int Frames,
    double DeltaSeconds,
    IReadOnlyList<ResourceReport.Mod> Mods,
    IReadOnlyList<ResourceReport.Cost> Systems,
    ResourceReport.Total WholeUpdate)
{
    /// <summary>A service's or a system's updates; the most expensive single one is measured for services only.</summary>
    internal readonly record struct Cost(string Name, int Calls, double Milliseconds, long Bytes, double? MaxMilliseconds = null);

    internal readonly record struct Total(double Milliseconds, long Bytes);

    /// <summary>The services of one mod, the most expensive first, and what they cost together.</summary>
    internal sealed record Mod(string Name, IReadOnlyList<Cost> Services)
    {
        public double Milliseconds { get; } = Services.Sum(service => service.Milliseconds);

        public long Bytes { get; } = Services.Sum(service => service.Bytes);
    }
}
