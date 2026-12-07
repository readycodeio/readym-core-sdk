using System.Diagnostics;
using Friflo.Engine.ECS.Systems;
using ReadyM.SDK.Client.Systems;

namespace ReadyM.SDK.Client.Metrics;

/// <summary>
/// Collects <see cref="IClientMetrics"/>. A frame costs it two array writes and a few additions; everything else
/// happens once a second, when a window closes, and the per-system breakdown only while somebody subscribes.
/// </summary>
/// <remarks>
/// GAME THREAD, except <see cref="RecordPing"/>, which the network thread calls. It reads no clock and holds no
/// game object: whoever owns the loop and the connection tells it of each frame and each ping, which is
/// <see cref="LiveClientMetrics"/> in a running client.
/// </remarks>
internal sealed class ClientMetrics : IClientMetrics
{
    public const int HistoryCapacity = 60;

    /// <summary>Systems a sample names. The tail is small change, and a list that long is not read.</summary>
    public const int NamedSystems = 8;

    /// <summary>Frames a window keeps for its percentile. Past it a frame still counts toward the mean and the maximum.</summary>
    private const int FrameCapacity = 1024;

    private const int RttUnknown = -1;

    private readonly SystemRoot _systems;
    private readonly Func<int> _entities;
    private readonly Func<int> _packetLossPercent;

    private readonly long[] _frameTicks = new long[FrameCapacity];
    private readonly long[] _updateTicks = new long[FrameCapacity];
    private int _frames;
    private int _updates;
    private long _frameSum;
    private long _frameMax;
    private long _updateSum;
    private long _updateMax;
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

    private readonly Dictionary<BaseSystem, SystemReading> _systemBaselines = [];
    private readonly List<ClientSystemSample> _breakdown = [];
    private ModSystemUpdates? _serviceHost;

    /// <summary>Each group's own timing switch as it was before a subscriber had them all on, a parent before its children.</summary>
    private readonly List<(SystemGroup Group, bool Monitored)> _monitoredBefore = [];
    private readonly HashSet<SystemGroup> _monitored = [];

    private readonly ClientMetricsSample[] _history = new ClientMetricsSample[HistoryCapacity];
    private int _historyCount;
    private int _historyNext;

    private Action<ClientMetricsSample>[] _subscribers = [];

    public ClientMetrics(SystemRoot systems, Func<int> entities, Func<int> packetLossPercent)
    {
        _systems = systems;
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
        // The first window somebody hears only takes the systems' totals, to measure the next from. Totals kept
        // from an earlier listener would count everything that ran unheard since.
        if (_subscribers.Length == 0)
            _systemBaselines.Clear();

        _subscribers = [.. _subscribers, onSample];
        return new Subscription(this, onSample);
    }

    private void Unsubscribe(Action<ClientMetricsSample> onSample)
    {
        _subscribers = [.. _subscribers.Where(subscriber => subscriber != onSample)];
        if (_subscribers.Length > 0)
            return;

        if (_serviceHost is { } host)
            host.Timings.Wanted = false;

        // Timing is the ECS's own switch and was somebody's choice before us. Setting a group sets every group under
        // it, so a child is put back after its parent, to what the child itself had.
        foreach (var (group, monitored) in _monitoredBefore)
            group.SetMonitorPerf(monitored);
        _monitoredBefore.Clear();
        _monitored.Clear();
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
            _lastFrameStarted = started;
        }
        else
        {
            var frame = started - _lastFrameStarted;
            _lastFrameStarted = started;
            if (_frames < FrameCapacity)
                _frameTicks[_frames] = frame;
            _frames++;
            _frameSum += frame;
            if (frame > _frameMax)
                _frameMax = frame;
        }

        if (_updates < FrameCapacity)
            _updateTicks[_updates] = updateTicks;
        _updates++;
        _updateSum += updateTicks;
        if (updateTicks > _updateMax)
            _updateMax = updateTicks;

        if (_frames > 0 && started - _windowStarted >= Stopwatch.Frequency)
            Close(started);
    }

    private void Close(long now)
    {
        var window = now - _windowStarted;
        var seconds = (double)window / Stopwatch.Frequency;

        var heard = _subscribers.Length > 0;
        var systems = heard ? TakeSystems(_frames) : [];
        var sample = new ClientMetricsSample(
            seconds,
            new ClientFrameSample(_frames, _frames / seconds, Ms(_frameSum) / _frames, Ms(Percentile99(_frameTicks, _frames)), Ms(_frameMax)),
            new ClientUpdateSample(_updates, Ms(_updateSum) / _updates, Ms(Percentile99(_updateTicks, _updates)), Ms(_updateMax), 100.0 * _updateSum / window),
            TakeRtt(),
            TakeRuntime(),
            _entities(),
            heard && _serviceHost is { } host ? host.Timings.Take(_frames) : [],
            systems);

        _windowStarted = now;
        _frames = 0;
        _updates = 0;
        _frameSum = 0;
        _frameMax = 0;
        _updateSum = 0;
        _updateMax = 0;

        _history[_historyNext] = sample;
        _historyNext = (_historyNext + 1) % HistoryCapacity;
        if (_historyCount < HistoryCapacity)
            _historyCount++;

        // The array is replaced, never changed, so one that unsubscribes while hearing a sample disturbs nothing
        foreach (var subscriber in _subscribers)
            subscriber(sample);
    }

    private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    /// <summary>Nearest rank, over the frames the window kept. Sorts them where they lie: the window is over.</summary>
    private static long Percentile99(long[] ticks, int recorded)
    {
        var kept = Math.Min(recorded, ticks.Length);
        Array.Sort(ticks, 0, kept);
        return ticks[(int)Math.Ceiling(0.99 * kept) - 1];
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

    private ClientRuntimeSample TakeRuntime()
    {
        var now = RuntimeReading.Take();
        var last = _hasRuntimeBaseline ? _lastRuntime : now;
        _lastRuntime = now;
        _hasRuntimeBaseline = true;

        return new ClientRuntimeSample(
            now.HeapBytes,
            now.AllocatedBytes - last.AllocatedBytes,
            (now.GcPauseTicks - last.GcPauseTicks) / (double)TimeSpan.TicksPerMillisecond,
            now.Collections - last.Collections);
    }

    /// <summary>Also finds the system that runs the mods' services, and has it time them from here on.</summary>
    private ClientSystemSample[] TakeSystems(int frames)
    {
        // Every time, because a group added since would otherwise go untimed. It only sets a flag on each group.
        RememberMonitoring(_systems);
        _systems.SetMonitorPerf(true);

        _breakdown.Clear();
        _serviceHost = null;
        AddSystems(_systems, frames);
        if (_serviceHost is { } host)
            host.Timings.Wanted = true;

        _breakdown.Sort(static (a, b) => b.MeanMs.CompareTo(a.MeanMs));
        var named = Math.Min(_breakdown.Count, NamedSystems);
        var result = new ClientSystemSample[named];
        _breakdown.CopyTo(0, result, 0, named);
        return result;
    }

    private void RememberMonitoring(SystemGroup group)
    {
        if (_monitored.Add(group))
            _monitoredBefore.Add((group, group.MonitorPerf));

        foreach (var system in group.ChildSystems)
        {
            if (system is SystemGroup child)
                RememberMonitoring(child);
        }
    }

    private void AddSystems(SystemGroup group, int frames)
    {
        foreach (var system in group.ChildSystems)
        {
            switch (system)
            {
                case SystemGroup child:
                    AddSystems(child, frames);
                    continue;
                // Its services are named one by one instead, and its own time is theirs added up
                case ModSystemUpdates services:
                    _serviceHost = services;
                    continue;
            }

            ref readonly var perf = ref system.Perf;
            var now = new SystemReading(perf.SumTicks, perf.SumMemory);
            var known = _systemBaselines.TryGetValue(system, out var last);
            _systemBaselines[system] = now;
            if (!known || now.Ticks == last.Ticks)
                continue;

            _breakdown.Add(new ClientSystemSample(system.Name, Ms(now.Ticks - last.Ticks) / frames, now.Memory - last.Memory));
        }
    }

    private readonly struct SystemReading(long ticks, long memory)
    {
        public readonly long Ticks = ticks;
        public readonly long Memory = memory;
    }

    private readonly struct RuntimeReading(long heapBytes, long allocatedBytes, long gcPauseTicks, int collections)
    {
        public readonly long HeapBytes = heapBytes;
        public readonly long AllocatedBytes = allocatedBytes;
        public readonly long GcPauseTicks = gcPauseTicks;
        public readonly int Collections = collections;

        public static RuntimeReading Take()
        {
            var collections = 0;
            for (var generation = 0; generation <= GC.MaxGeneration; generation++)
                collections += GC.CollectionCount(generation);

#if NET
            return new RuntimeReading(GC.GetTotalMemory(false), GC.GetTotalAllocatedBytes(false), GC.GetTotalPauseDuration().Ticks, collections);
#else
            // An older runtime counts neither what it allocated nor how long its collector paused
            return new RuntimeReading(GC.GetTotalMemory(false), 0, 0, collections);
#endif
        }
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
