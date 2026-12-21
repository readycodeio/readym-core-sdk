using System.Diagnostics;
using ReadyM.Api.Multiplayer.Metrics;
using ReadyM.SDK.Services;

namespace ReadyM.SDK.Client.Metrics;

/// <summary>
/// Collects <see cref="IClientMetrics"/>. A frame costs it two array writes and a few additions; everything else
/// happens once a second, when a window closes, and the breakdown by service and system only while somebody
/// subscribes.
/// </summary>
/// <remarks>
/// GAME THREAD, except <see cref="RecordPing"/>, which the network thread calls. It reads no clock and holds no
/// game object: whoever owns the loop and the connection tells it of each frame and each ping, which is
/// <see cref="LiveClientMetrics"/> in a running client.
/// <para>
/// WHAT IS THE CLIENT'S ALONE IS HERE: frames and the round trip. The timing of services and systems, the windows
/// and the runtime's counters are the ones the server measures itself with.
/// </para>
/// </remarks>
internal sealed class ClientMetrics : IClientMetrics
{
    public const int HistoryCapacity = 60;

    /// <summary>Systems a sample names.</summary>
    public const int NamedSystems = 8;

    /// <summary>Frames a window keeps for its percentile.</summary>
    private const int FrameCapacity = 1024;

    private const int RttUnknown = -1;

    private readonly Func<int> _entities;
    private readonly Func<int> _packetLossPercent;

    private readonly DurationWindow _frames = new(FrameCapacity);
    private readonly DurationWindow _updates = new(FrameCapacity);
    private long _windowStarted;
    private long _lastFrameStarted;
    private bool _started;

    private int _latestRtt = RttUnknown;
    private readonly int[] _rtt = new int[HistoryCapacity];
    private readonly int[] _rttSorted = new int[HistoryCapacity];
    private int _rttCount;
    private int _rttNext;

    private RuntimeReading _lastRuntime;
    private bool _hasRuntimeBaseline;

    private readonly SystemTimings _systems;
    private readonly Func<ServiceTimings?> _services;

    private readonly ClientMetricsSample[] _history = new ClientMetricsSample[HistoryCapacity];
    private int _historyCount;
    private int _historyNext;

    private Action<ClientMetricsSample>[] _subscribers = [];

    /// <param name="systems">What the systems cost, a window at a time.</param>
    /// <param name="services">What the mods' services cost, once there are services to time.</param>
    /// <param name="entities">How many entities the world holds.</param>
    /// <param name="packetLossPercent">The connection's packet loss, in percent.</param>
    public ClientMetrics(SystemTimings systems, Func<ServiceTimings?> services, Func<int> entities, Func<int> packetLossPercent)
    {
        _systems = systems;
        _services = services;
        _entities = entities;
        _packetLossPercent = packetLossPercent;
    }

    public ClientMetricsSample[] History()
    {
        var history = new ClientMetricsSample[_historyCount];
        var oldest = _historyCount < HistoryCapacity ? 0 : _historyNext;
        for (var i = 0; i < _historyCount; i++)
            history[i] = _history[(oldest + i) % HistoryCapacity];

        return history;
    }

    public IDisposable Subscribe(Action<ClientMetricsSample> onSample)
    {
        _subscribers = [.. _subscribers, onSample];
        return new Subscription(this, onSample);
    }

    private void Unsubscribe(Action<ClientMetricsSample> onSample)
    {
        var kept = new List<Action<ClientMetricsSample>>(_subscribers.Length);
        foreach (var subscriber in _subscribers)
        {
            if (subscriber != onSample)
                kept.Add(subscriber);
        }

        _subscribers = [.. kept];
        if (_subscribers.Length > 0)
            return;

        // What ran unheard is nobody's window: the next listener starts its own
        _systems.Stop();
        if (_services() is { } services)
            services.Wanted = false;
    }

    /// <summary>NETWORK THREAD. The connection measured a round trip.</summary>
    internal void RecordPing(int rttMs) => Volatile.Write(ref _latestRtt, rttMs);

    /// <summary>One frame's update ran. Both are in <see cref="Stopwatch"/> ticks: when it started, and how long it took.</summary>
    internal void RecordFrame(long started, long updateTicks)
    {
        if (!_started)
        {
            _started = true;
            _windowStarted = started;
        }
        else
        {
            _frames.Add(started - _lastFrameStarted);
        }

        _lastFrameStarted = started;
        _updates.Add(updateTicks);

        if (_frames.Count > 0 && started - _windowStarted >= Stopwatch.Frequency)
            Close(started);
    }

    private void Close(long now)
    {
        var window = now - _windowStarted;
        var seconds = (double)window / Stopwatch.Frequency;
        var frames = _frames.Take();
        var updates = _updates.Take();

        // The systems first: in a running client, reading them is what finds the services' timings
        var heard = _subscribers.Length > 0;
        var systems = heard ? _systems.Take(frames.Count) : [];
        var mods = heard && _services() is { } services ? TakeServices(services, frames.Count) : [];

        var sample = new ClientMetricsSample(
            seconds,
            new ClientFrameSample(frames.Count, frames.Count / seconds, frames.MeanMs, frames.P99Ms, frames.MaxMs),
            new ClientUpdateSample(updates.Count, updates.MeanMs, updates.P99Ms, updates.MaxMs, 100.0 * updates.SumTicks / window),
            TakeRtt(),
            TakeRuntime(),
            _entities(),
            mods,
            systems);

        _windowStarted = now;

        _history[_historyNext] = sample;
        _historyNext = (_historyNext + 1) % HistoryCapacity;
        if (_historyCount < HistoryCapacity)
            _historyCount++;

        // The array is replaced, never changed, so one that unsubscribes while hearing a sample disturbs nothing
        foreach (var subscriber in _subscribers)
            subscriber(sample);
    }

    /// <summary>Has the services timed from here on, so the first window somebody hears has none to report.</summary>
    private static ModSample[] TakeServices(ServiceTimings services, int frames)
    {
        services.Wanted = true;
        return services.Take(frames);
    }

    private ClientRttSample TakeRtt()
    {
        var latest = Volatile.Read(ref _latestRtt);
        if (latest == RttUnknown)
            return new ClientRttSample(false, 0, 0, 0, 0);

        _rtt[_rttNext] = latest;
        _rttNext = (_rttNext + 1) % HistoryCapacity;
        if (_rttCount < HistoryCapacity)
            _rttCount++;

        Array.Copy(_rtt, _rttSorted, _rttCount);
        Array.Sort(_rttSorted, 0, _rttCount);
        long sum = 0;
        for (var i = 0; i < _rttCount; i++)
            sum += _rttSorted[i];

        return new ClientRttSample(true, latest, (double)sum / _rttCount, _rttSorted[(int)Math.Ceiling(0.99 * _rttCount) - 1], _packetLossPercent());
    }

    private RuntimeUse TakeRuntime()
    {
        var now = ReadRuntime();
        var last = _hasRuntimeBaseline ? _lastRuntime : now;
        _lastRuntime = now;
        _hasRuntimeBaseline = true;

        return now.Since(last);
    }

    private static RuntimeReading ReadRuntime()
    {
#if NET
        return new RuntimeReading(
            GC.GetTotalMemory(false), GC.GetTotalAllocatedBytes(false), GC.GetTotalPauseDuration().Ticks,
            GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2));
#else
        // An older runtime counts neither what it allocated nor how long its collector paused
        return new RuntimeReading(GC.GetTotalMemory(false), 0, 0, GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2));
#endif
    }

    private sealed class Subscription(ClientMetrics metrics, Action<ClientMetricsSample> onSample) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            metrics.Unsubscribe(onSample);
        }
    }
}
