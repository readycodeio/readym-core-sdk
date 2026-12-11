using System.Diagnostics;
using BenchmarkDotNet.Attributes;
using Friflo.Engine.ECS.Systems;
using ReadyM.Api.Multiplayer.Metrics;
using ReadyM.SDK.Client.Metrics;

namespace ReadyM.SDK.Tests.Benchmarks;

/// <summary>
/// What the client's metrics cost the game: every frame, and once a second when a window closes.
/// </summary>
/// <remarks>
/// The metrics are always on, in Release too, so the frame's share has to be noise beside a frame. The window's
/// share runs once a second and is allowed to be microseconds.
/// </remarks>
[MemoryDiagnoser]
[InProcess]
public class ClientMetricsBenchmarks
{
    /// <summary>Systems in the world. The breakdown reads each one's totals when a window closes.</summary>
    [Params(40, 200)]
    public int Systems { get; set; }

    private const int FramesPerWindow = 144;

    private ClientMetrics _unheard = null!;
    private ClientMetrics _heard = null!;
    private ClientMetricsFeed _feed = null!;
    private ClientMetrics _fed = null!;
    private long _now;
    private long _frame;

    [GlobalSetup]
    public void Setup()
    {
        _frame = Stopwatch.Frequency / FramesPerWindow;
        _unheard = Make();
        _heard = Make();
        _heard.Subscribe(static _ => { });
        _fed = Make();
        _feed = new ClientMetricsFeed(_fed);
        _feed.Open(static (_, _) => { });
    }

    private ClientMetrics Make()
    {
        var systems = new SystemRoot();
        for (var i = 0; i < Systems; i++)
            systems.Add(new Idle($"System{i}"));
        systems.SetMonitorPerf(true);
        systems.Update(default);

        var metrics = new ClientMetrics(new SystemTimings(new EcsSystemCosts(systems, static _ => false), ClientMetrics.NamedSystems),
            static () => null, static () => 1000, static () => 0);
        metrics.RecordPing(40);
        return metrics;
    }

    /// <summary>A second of frames with nobody listening, which is every second of an ordinary session.</summary>
    [Benchmark(Baseline = true)]
    public void A_second_unheard() => Second(_unheard);

    /// <summary>The same with a subscriber, so the window also works out which systems the time went to.</summary>
    [Benchmark]
    public void A_second_heard() => Second(_heard);

    /// <summary>The same with the feed open, so the window is also written out as JSON.</summary>
    [Benchmark]
    public void A_second_fed_to_a_display() => Second(_fed);

    private void Second(ClientMetrics metrics)
    {
        for (var i = 0; i <= FramesPerWindow; i++)
        {
            _now += _frame;
            metrics.RecordFrame(_now, _frame / 10);
        }
    }

    private sealed class Idle(string name) : BaseSystem
    {
        public override string Name => name;
    }
}
