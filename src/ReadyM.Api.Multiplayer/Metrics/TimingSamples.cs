namespace ReadyM.Api.Multiplayer.Metrics;

/// <summary>The services of one mod that updated during a window, and what they cost together.</summary>
/// <remarks>
/// Settable, as <see cref="ServiceSample"/> is, because a server reads these back from JSON: its mods are timed in
/// their own runtime and handed to the server's as text.
/// </remarks>
internal struct ModSample(string name, double meanMs, ServiceSample[] services)
{
    /// <summary>The mod's assembly.</summary>
    public string Name { get; set; } = name;

    /// <summary>Its services' time per update of the loop, added up.</summary>
    public double MeanMs { get; set; } = meanMs;

    /// <summary>Costliest first.</summary>
    public ServiceSample[] Services { get; set; } = services;
}

/// <summary>What the updates of one [Service] cost during a window.</summary>
internal struct ServiceSample(string name, double meanMs, double maxMs)
{
    public string Name { get; set; } = name;

    /// <summary>Its time per update of the loop, averaged over the window.</summary>
    public double MeanMs { get; set; } = meanMs;

    /// <summary>Its longest single update, which is what a hitch shows up in and a mean hides.</summary>
    public double MaxMs { get; set; } = maxMs;
}

/// <summary>What one ECS system cost during a window.</summary>
internal readonly struct SystemSample(string name, double meanMs, long allocatedBytes)
{
    public string Name { get; } = name;

    /// <summary>Its time per update of the loop, averaged over the window.</summary>
    public double MeanMs { get; } = meanMs;

    /// <summary>Bytes it allocated during the window.</summary>
    public long AllocatedBytes { get; } = allocatedBytes;
}
