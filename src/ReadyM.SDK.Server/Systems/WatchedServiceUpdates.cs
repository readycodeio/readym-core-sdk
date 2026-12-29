using System.Diagnostics;
using Microsoft.Extensions.Logging;
using ReadyM.Relay.Server.Sdk.Interop;
using ReadyM.SDK.Services;

namespace ReadyM.SDK.Server.Systems;

/// <summary>
/// Updates the mods' services, and while the server is watching, times each and posts a window of it to the
/// <see cref="ModTimingsBoard"/> every second. Unwatched it is the plain loop and measures nothing.
/// </summary>
/// <remarks>ONE THREAD, the one that runs the updates.</remarks>
/// <param name="board">Where each watched window is posted, and which says whether the server is watching.</param>
/// <param name="time">The clock the services are timed on: the system's, or a test's.</param>
internal sealed class WatchedServiceUpdates(ModTimingsBoard board, ILogger logger, TimeProvider? time = null)
{
    private readonly ServiceTimings _timings = new(logger, time);
    private long _windowStarted;
    private int _windowUpdates;
    private bool _watched;

    /// <param name="now">In <see cref="Stopwatch"/> ticks.</param>
    public void Update(IReadOnlyList<IUpdatingService> services, in UpdateTime moment, long now)
    {
        if (!board.IsWatched(now))
        {
            // What was posted describes a second long gone, and a part of a window is no measurement
            if (_watched)
            {
                _watched = false;
                _timings.Wanted = false;
                board.Clear();
            }

            foreach (var service in services)
            {
                try
                {
                    service.Update(in moment);
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Service update {Service}.Update of mod '{Mod}' threw, it is skipped this frame",
                        service.GetType().FullName, service.GetType().Assembly.GetName().Name);
                }
            }

            return;
        }

        if (!_watched)
        {
            _watched = true;
            _timings.Wanted = true;
            _windowStarted = now;
            _windowUpdates = 0;
        }

        _timings.UpdateTimed(services, in moment);
        _windowUpdates++;

        if (now - _windowStarted < Stopwatch.Frequency)
            return;

        board.Post(_timings.Take(_windowUpdates));
        _windowStarted = now;
        _windowUpdates = 0;
    }
}
