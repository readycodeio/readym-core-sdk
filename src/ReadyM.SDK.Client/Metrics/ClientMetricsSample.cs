namespace ReadyM.SDK.Client.Metrics;

/// <summary>One window of the client's own performance, about a second long.</summary>
public sealed class ClientMetricsSample(
    double durationSeconds,
    ClientFrameSample frames,
    ClientUpdateSample ecs,
    ClientRttSample rtt,
    ClientRuntimeSample runtime,
    int entities,
    ClientModSample[] mods,
    ClientSystemSample[] systems)
{
    public double DurationSeconds { get; } = durationSeconds;
    public ClientFrameSample Frames { get; } = frames;
    public ClientUpdateSample Ecs { get; } = ecs;
    public ClientRttSample Rtt { get; } = rtt;
    public ClientRuntimeSample Runtime { get; } = runtime;

    /// <summary>Entities in the client's world when the window closed.</summary>
    public int Entities { get; } = entities;

    /// <summary>
    /// What each mod's services cost during the window, the costliest mod first. Empty while nobody subscribes:
    /// a service is only timed for somebody.
    /// </summary>
    public ClientModSample[] Mods { get; } = mods;

    /// <summary>
    /// The costliest ECS systems of the window, costliest first. They are the engine's and the SDK's own, which
    /// a mod does not write. Empty while nobody subscribes.
    /// </summary>
    public ClientSystemSample[] Systems { get; } = systems;
}

/// <summary>The game's frames, timed between one update and the next.</summary>
public readonly struct ClientFrameSample(int count, double perSecond, double meanMs, double p99Ms, double maxMs)
{
    public int Count { get; } = count;
    public double PerSecond { get; } = perSecond;
    public double MeanMs { get; } = meanMs;

    /// <summary>The frame time 99 of 100 frames stayed under, which is what a stutter moves.</summary>
    public double P99Ms { get; } = p99Ms;
    public double MaxMs { get; } = maxMs;
}

/// <summary>The time each frame spent in the ECS update: every system, and every mod service with them.</summary>
public readonly struct ClientUpdateSample(int count, double meanMs, double p99Ms, double maxMs, double busyPercent)
{
    public int Count { get; } = count;
    public double MeanMs { get; } = meanMs;
    public double P99Ms { get; } = p99Ms;
    public double MaxMs { get; } = maxMs;

    /// <summary>The share of the window spent updating, of a hundred.</summary>
    public double BusyPercent { get; } = busyPercent;
}

/// <summary>The round trip to the server, in milliseconds. The mean and p99 are over the kept history.</summary>
public readonly struct ClientRttSample(bool known, int latestMs, double meanMs, double p99Ms, int packetLossPercent)
{
    /// <summary>False until the connection has measured one: a round trip of zero is not what that is.</summary>
    public bool Known { get; } = known;
    public int LatestMs { get; } = latestMs;
    public double MeanMs { get; } = meanMs;
    public double P99Ms { get; } = p99Ms;
    public int PacketLossPercent { get; } = packetLossPercent;
}

/// <summary>The .NET runtime the mods run in.</summary>
public readonly struct ClientRuntimeSample(long heapBytes, long allocatedBytes, double gcPauseMs, int collections)
{
    public long HeapBytes { get; } = heapBytes;

    /// <summary>Bytes allocated during the window, collected since or not.</summary>
    public long AllocatedBytes { get; } = allocatedBytes;

    /// <summary>How long the garbage collector held the runtime's threads during the window.</summary>
    public double GcPauseMs { get; } = gcPauseMs;
    public int Collections { get; } = collections;
}

/// <summary>The services of one mod that updated during the window, and what they cost together.</summary>
public readonly struct ClientModSample(string name, double meanMs, ClientServiceSample[] services)
{
    /// <summary>The mod's assembly.</summary>
    public string Name { get; } = name;

    /// <summary>Its services' time per frame, added up.</summary>
    public double MeanMs { get; } = meanMs;

    /// <summary>Costliest first.</summary>
    public ClientServiceSample[] Services { get; } = services;
}

/// <summary>What the updates of one [Service] cost during the window.</summary>
public readonly struct ClientServiceSample(string name, double meanMs, double maxMs)
{
    public string Name { get; } = name;

    /// <summary>Its time per frame, averaged over the window's frames.</summary>
    public double MeanMs { get; } = meanMs;

    /// <summary>Its longest single update, which is what a hitch shows up in and a mean hides.</summary>
    public double MaxMs { get; } = maxMs;
}

/// <summary>What one ECS system cost during the window.</summary>
public readonly struct ClientSystemSample(string name, double meanMs, long allocatedBytes)
{
    public string Name { get; } = name;

    /// <summary>Its time per frame, averaged over the window's frames.</summary>
    public double MeanMs { get; } = meanMs;

    /// <summary>Bytes it allocated during the window.</summary>
    public long AllocatedBytes { get; } = allocatedBytes;
}
