using System.Diagnostics;
using ReadyM.Relay.Server.Sdk.Interop;
using ReadyM.SDK.Services;

namespace ReadyM.SDK.Server.Systems;

/// <summary>
/// Updates the mods' services, and while the server is watching, times each and posts a window of it to the
/// <see cref="ModTimingsBoard"/> every second. Unwatched it is the plain loop and measures nothing.
/// </summary>
/// <remarks>ONE THREAD, the one that runs the updates.</remarks>
internal sealed class WatchedServiceUpdates(ModTimingsBoard board)
{
    private readonly ServiceTimings _timings = new();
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
                service.Update(in moment);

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
