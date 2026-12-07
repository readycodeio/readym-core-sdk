using System.Diagnostics;
using ReadyM.SDK.Services;

namespace ReadyM.SDK.Client.Metrics;

/// <summary>
/// How long each mod service's update took, added up until the metrics take it. Only filled while
/// <see cref="Wanted"/>: timing a service costs two timestamps a frame, which nobody pays for an unread number.
/// </summary>
/// <remarks>GAME THREAD.</remarks>
internal sealed class ServiceTimings
{
    private IReadOnlyList<IUpdatingService>? _services;
    private string[] _names = [];
    private string[] _mods = [];
    private long[] _ticks = [];
    private long[] _longest = [];

    /// <summary>Unwanted, it also forgets what it had added up: a part of a window is no measurement.</summary>
    public bool Wanted
    {
        get;
        set
        {
            field = value;
            if (!value)
                Clear();
        }
    }

    /// <summary>Runs the services in order, timing each.</summary>
    public void UpdateTimed(IReadOnlyList<IUpdatingService> services, in UpdateTime moment)
    {
        if (!ReferenceEquals(services, _services))
        {
            _services = services;
            _names = [.. services.Select(service => service.GetType().Name)];
            _mods = [.. services.Select(service => service.GetType().Assembly.GetName().Name ?? "(unnamed assembly)")];
            _ticks = new long[services.Count];
            _longest = new long[services.Count];
        }

        for (var i = 0; i < services.Count; i++)
        {
            var service = services[i];

            // Its update would return at once, and a mod that is off should not appear as one that costs nothing
            if (!service.Switch.On)
                continue;

            var started = Stopwatch.GetTimestamp();
            service.Update(in moment);
            var ticks = Stopwatch.GetTimestamp() - started;
            _ticks[i] += ticks;
            if (ticks > _longest[i])
                _longest[i] = ticks;
        }
    }

    /// <summary>
    /// Empties the totals: the services that updated, under their mods, as time per frame over
    /// <paramref name="frames"/>. The costliest mod comes first, and in it the costliest service.
    /// </summary>
    public ClientModSample[] Take(int frames)
    {
        var mods = Enumerable.Range(0, _ticks.Length)
            .Where(i => _ticks[i] > 0)
            .GroupBy(i => _mods[i])
            .Select(mod => new ClientModSample(
                mod.Key,
                mod.Sum(i => Ms(_ticks[i])) / frames,
                [.. mod.OrderByDescending(i => _ticks[i]).Select(i => new ClientServiceSample(_names[i], Ms(_ticks[i]) / frames, Ms(_longest[i])))]))
            .OrderByDescending(mod => mod.MeanMs)
            .ToArray();

        Clear();
        return mods;
    }

    private void Clear()
    {
        Array.Clear(_ticks, 0, _ticks.Length);
        Array.Clear(_longest, 0, _longest.Length);
    }

    private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
}
