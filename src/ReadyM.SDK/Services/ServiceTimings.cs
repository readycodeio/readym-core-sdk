using System.Diagnostics;
using Microsoft.Extensions.Logging;
using ReadyM.Api.Multiplayer.Metrics;

namespace ReadyM.SDK.Services;

/// <summary>
/// Runs the mods' services with each one's update timed, on the client and on the server alike. Only used while
/// <see cref="Wanted"/>: timing a service costs two timestamps an update, which nobody pays for an unread number.
/// </summary>
/// <remarks>ONE THREAD, the one that runs the updates.</remarks>
/// <param name="time">The clock the updates are timed on: the system's, or a test's.</param>
internal sealed class ServiceTimings(ILogger logger, TimeProvider? time = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly UpdateTimings _timings = new();
    private IReadOnlyList<IUpdatingService>? _services;

    /// <summary>Unwanted, it also forgets what it had added up: a part of a window is no measurement.</summary>
    public bool Wanted
    {
        get;
        set
        {
            field = value;
            if (!value)
                _timings.Clear();
        }
    }

    /// <summary>Runs the services in order, timing each.</summary>
    public void UpdateTimed(IReadOnlyList<IUpdatingService> services, in UpdateTime moment)
    {
        if (!ReferenceEquals(services, _services))
        {
            _services = services;
            _timings.Fit(
                [.. services.Select(service => service.GetType().Name)],
                [.. services.Select(service => service.GetType().Assembly.GetName().Name ?? "(unnamed assembly)")]);
        }

        for (var i = 0; i < services.Count; i++)
        {
            var service = services[i];

            // Its update would return at once, and a mod that is off should not appear as one that costs nothing
            if (!service.Switch.On)
                continue;

            var started = _time.GetTimestamp();

            try
            {
                service.Update(in moment);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Service update {Service}.Update of mod '{Mod}' threw, it is skipped this frame",
                    service.GetType().FullName, service.GetType().Assembly.GetName().Name);
            }

            _timings.Add(i, (_time.GetTimestamp() - started) * Stopwatch.Frequency / _time.TimestampFrequency);
        }
    }

    /// <summary>
    /// Empties the totals: the services that updated, under their mods, as time per update of the loop over
    /// <paramref name="updates"/>. The costliest mod comes first, and in it the costliest service.
    /// </summary>
    public ModSample[] Take(int updates) => _timings.Take(updates);
}
