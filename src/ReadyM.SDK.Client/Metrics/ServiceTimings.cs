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
    private string[] _names = [];
    private long[] _ticks = [];

    /// <summary>Unwanted, it also forgets what it had added up: a part of a window is no measurement.</summary>
    public bool Wanted
    {
        get;
        set
        {
            field = value;
            if (!value)
                Array.Clear(_ticks, 0, _ticks.Length);
        }
    }

    /// <summary>Runs every service, timing each.</summary>
    public void UpdateTimed(IReadOnlyList<IUpdatingService> services, in UpdateTime moment)
    {
        if (_names.Length != services.Count)
        {
            _names = [.. services.Select(service => service.GetType().Name)];
            _ticks = new long[services.Count];
        }

        for (var i = 0; i < services.Count; i++)
        {
            var started = Stopwatch.GetTimestamp();
            services[i].Update(in moment);
            _ticks[i] += Stopwatch.GetTimestamp() - started;
        }
    }

    /// <summary>Empties the totals into <paramref name="breakdown"/>, as time per frame over <paramref name="frames"/>.</summary>
    public void TakeInto(List<ClientSystemSample> breakdown, int frames)
    {
        for (var i = 0; i < _ticks.Length; i++)
        {
            if (_ticks[i] > 0)
                breakdown.Add(new ClientSystemSample(_names[i], ClientSystemKind.Service, _ticks[i] * 1000.0 / Stopwatch.Frequency / frames, 0));

            _ticks[i] = 0;
        }
    }
}
