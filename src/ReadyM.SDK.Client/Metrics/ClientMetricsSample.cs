using ReadyM.Api.Multiplayer.Metrics;

namespace ReadyM.SDK.Client.Metrics;

/// <summary>One window of the client's own performance, about a second long.</summary>
internal sealed class ClientMetricsSample(
    double durationSeconds,
    ClientFrameSample frames,
    ClientUpdateSample ecs,
    ClientRttSample rtt,
    RuntimeUse runtime,
    int entities,
    ModSample[] mods,
    SystemSample[] systems)
{
    public double DurationSeconds { get; } = durationSeconds;
    public ClientFrameSample Frames { get; } = frames;
    public ClientUpdateSample Ecs { get; } = ecs;
    public ClientRttSample Rtt { get; } = rtt;

    /// <summary>The .NET runtime the mods run in.</summary>
    public RuntimeUse Runtime { get; } = runtime;

    /// <summary>Entities in the client's world when the window closed.</summary>
    public int Entities { get; } = entities;

    /// <summary>
    /// What each mod's services cost during the window, the costliest mod first. Empty while nobody subscribes:
    /// a service is only timed for somebody.
    /// </summary>
    public ModSample[] Mods { get; } = mods;

    /// <summary>
    /// The costliest ECS systems of the window, costliest first. They are the engine's and the SDK's own, which
    /// a mod does not write. Empty while nobody subscribes.
    /// </summary>
    public SystemSample[] Systems { get; } = systems;
}

/// <summary>The game's frames, timed between one update and the next.</summary>
internal readonly struct ClientFrameSample(int count, double perSecond, double meanMs, double p99Ms, double maxMs)
{
    public int Count { get; } = count;
    public double PerSecond { get; } = perSecond;
    public double MeanMs { get; } = meanMs;

    /// <summary>The frame time 99 of 100 frames stayed under, which is what a stutter moves.</summary>
    public double P99Ms { get; } = p99Ms;
    public double MaxMs { get; } = maxMs;
}

/// <summary>The time each frame spent in the ECS update: every system, and every mod service with them.</summary>
internal readonly struct ClientUpdateSample(int count, double meanMs, double p99Ms, double maxMs, double busyPercent)
{
    public int Count { get; } = count;
    public double MeanMs { get; } = meanMs;
    public double P99Ms { get; } = p99Ms;
    public double MaxMs { get; } = maxMs;

    /// <summary>The share of the window spent updating, of a hundred.</summary>
    public double BusyPercent { get; } = busyPercent;
}

/// <summary>The round trip to the server, in milliseconds. The mean and p99 are over the kept history.</summary>
internal readonly struct ClientRttSample(bool known, int latestMs, double meanMs, double p99Ms, int packetLossPercent)
{
    /// <summary>False until the connection has measured one: a round trip of zero is not what that is.</summary>
    public bool Known { get; } = known;
    public int LatestMs { get; } = latestMs;
    public double MeanMs { get; } = meanMs;
    public double P99Ms { get; } = p99Ms;
    public int PacketLossPercent { get; } = packetLossPercent;
}
