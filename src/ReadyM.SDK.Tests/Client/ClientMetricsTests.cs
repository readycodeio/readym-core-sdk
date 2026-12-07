using System.Diagnostics;
using System.Text.Json;
using Friflo.Engine.ECS.Systems;
using ReadyM.Api.Multiplayer.Metrics;
using ReadyM.SDK.Client.Metrics;
using ReadyM.SDK.Services;
using ReadyM.SDK.Tests.ExternalMod;

namespace ReadyM.SDK.Tests.Client;

/// <summary>
/// The client's own performance, as its metrics report it. Frame and update times are fed in as timestamps, so
/// every number about them is exact; only the systems' own times come from a real clock.
/// </summary>
public class ClientMetricsTests
{
    private static readonly long Second = Stopwatch.Frequency;
    private static readonly long Millisecond = Stopwatch.Frequency / 1000;

    private readonly SystemRoot _systems = new();
    private readonly ClientMetrics _metrics;
    private int _entities;
    private int _packetLoss;
    private long _now = 1_000 * Stopwatch.Frequency;

    public ClientMetricsTests()
    {
        _metrics = new ClientMetrics(_systems, () => _entities, () => _packetLoss);
    }

    /// <summary>A frame that started <paramref name="afterMs"/> after the last one, and updated for <paramref name="updateMs"/>.</summary>
    private void Frame(int afterMs, int updateMs = 1)
    {
        _now += afterMs * Millisecond;
        _systems.Update(default);
        _metrics.RecordFrame(_now, updateMs * Millisecond);
    }

    /// <summary>The first frame only starts the clock. Then whole windows of four frames, each a second long.</summary>
    private void Windows(int count)
    {
        if (_metrics.History().Length == 0 && count > 0)
            Frame(afterMs: 0);

        for (var i = 0; i < count * 4; i++)
            Frame(afterMs: 250);
    }

    [Fact]
    public void A_window_closes_on_the_frame_that_completes_its_second()
    {
        Frame(afterMs: 0);
        Frame(afterMs: 250);
        Frame(afterMs: 250);
        Frame(afterMs: 250);
        Assert.Empty(_metrics.History());

        Frame(afterMs: 250);

        var sample = Assert.Single(_metrics.History());
        Assert.Equal(1.0, sample.DurationSeconds, 9);
    }

    [Fact]
    public void Frames_are_timed_from_one_update_to_the_next()
    {
        Frame(afterMs: 0);
        Frame(afterMs: 100);
        Frame(afterMs: 200);
        Frame(afterMs: 300);
        Frame(afterMs: 400);

        var frames = Assert.Single(_metrics.History()).Frames;

        // Four frames between five updates, over exactly a second
        Assert.Equal(4, frames.Count);
        Assert.Equal(4.0, frames.PerSecond, 9);
        Assert.Equal(250.0, frames.MeanMs, 6);
        Assert.Equal(400.0, frames.MaxMs, 6);
        Assert.Equal(400.0, frames.P99Ms, 6);
    }

    [Fact]
    public void One_slow_frame_in_a_hundred_moves_the_maximum_and_not_the_99th_percentile()
    {
        Frame(afterMs: 0);
        for (var i = 0; i < 99; i++)
            Frame(afterMs: 10);
        Frame(afterMs: 50);

        var frames = Assert.Single(_metrics.History()).Frames;

        Assert.Equal(100, frames.Count);
        Assert.Equal(10.0, frames.P99Ms, 6);
        Assert.Equal(50.0, frames.MaxMs, 6);
        Assert.Equal((99 * 10.0 + 50.0) / 100, frames.MeanMs, 6);
    }

    [Fact]
    public void The_update_is_reported_apart_from_the_frame_it_ran_in()
    {
        Frame(afterMs: 0, updateMs: 2);
        Frame(afterMs: 250, updateMs: 4);
        Frame(afterMs: 250, updateMs: 6);
        Frame(afterMs: 250, updateMs: 8);
        Frame(afterMs: 250, updateMs: 30);

        var ecs = Assert.Single(_metrics.History()).Ecs;

        // Five updates in the window, the first frame's with them: it ran, though no frame is timed up to it
        Assert.Equal(5, ecs.Count);
        Assert.Equal(10.0, ecs.MeanMs, 6);
        Assert.Equal(30.0, ecs.MaxMs, 6);
        Assert.Equal(30.0, ecs.P99Ms, 6);
        Assert.Equal(5.0, ecs.BusyPercent, 6);
    }

    [Fact]
    public void A_window_starts_from_nothing_so_one_bad_second_does_not_colour_the_next()
    {
        Frame(afterMs: 0, updateMs: 1);
        Frame(afterMs: 1000, updateMs: 900);
        Frame(afterMs: 500, updateMs: 1);
        Frame(afterMs: 500, updateMs: 1);

        var history = _metrics.History();

        Assert.Equal(2, history.Length);
        Assert.Equal(1000.0, history[0].Frames.MaxMs, 6);
        Assert.Equal(500.0, history[1].Frames.MaxMs, 6);
        Assert.Equal(2, history[1].Frames.Count);
        Assert.Equal(1.0, history[1].Ecs.MaxMs, 6);
        Assert.Equal(2, history[1].Ecs.Count);
    }

    [Fact]
    public void The_entity_count_is_read_when_the_window_closes()
    {
        _entities = 7;
        Windows(1);
        _entities = 9;
        Windows(1);

        Assert.Equal([7, 9], _metrics.History().Select(sample => sample.Entities));
    }

    [Fact]
    public void History_keeps_the_last_minute_oldest_first()
    {
        for (var i = 0; i < ClientMetrics.HistoryCapacity + 5; i++)
        {
            _entities = i;
            Windows(1);
        }

        var history = _metrics.History();

        Assert.Equal(ClientMetrics.HistoryCapacity, history.Length);
        Assert.Equal(Enumerable.Range(5, ClientMetrics.HistoryCapacity), history.Select(sample => sample.Entities));
    }

    [Fact]
    public void A_subscriber_hears_each_new_sample_and_none_after_it_leaves()
    {
        Windows(2);
        var heard = new List<ClientMetricsSample>();

        var subscription = _metrics.Subscribe(heard.Add);
        Assert.Empty(heard);

        Windows(2);
        Assert.Equal(_metrics.History()[2..], heard);

        subscription.Dispose();
        subscription.Dispose();
        Windows(1);
        Assert.Equal(2, heard.Count);
    }

    [Fact]
    public void A_subscriber_that_leaves_while_hearing_a_sample_does_not_cost_the_others_theirs()
    {
        var heardByOther = 0;
        IDisposable? leaving = null;
        leaving = _metrics.Subscribe(_ => leaving!.Dispose());
        _metrics.Subscribe(_ => heardByOther++);

        Windows(2);

        Assert.Equal(2, heardByOther);
    }

    [Fact]
    public void The_round_trip_is_unknown_until_the_connection_measures_one()
    {
        _packetLoss = 3;
        Windows(1);

        var rtt = Assert.Single(_metrics.History()).Rtt;

        Assert.False(rtt.Known);
        Assert.Equal(0, rtt.PacketLossPercent);
    }

    [Fact]
    public void The_round_trip_is_the_latest_measured_with_the_mean_and_p99_over_the_history()
    {
        _packetLoss = 3;
        _metrics.RecordPing(40);
        Windows(1);
        _metrics.RecordPing(90);
        _metrics.RecordPing(60);
        Windows(1);

        var rtt = _metrics.History()[1].Rtt;

        Assert.True(rtt.Known);
        Assert.Equal(60, rtt.LatestMs);
        Assert.Equal(50.0, rtt.MeanMs, 9);
        Assert.Equal(60.0, rtt.P99Ms, 9);
        Assert.Equal(3, rtt.PacketLossPercent);
    }

    [Fact]
    public void The_round_trip_history_forgets_what_is_older_than_a_minute()
    {
        _metrics.RecordPing(500);
        Windows(1);
        _metrics.RecordPing(20);
        Windows(ClientMetrics.HistoryCapacity);

        var rtt = _metrics.History()[^1].Rtt;

        Assert.Equal(20.0, rtt.MeanMs, 9);
        Assert.Equal(20.0, rtt.P99Ms, 9);
    }

    [Fact]
    public void The_runtime_reports_what_the_window_allocated_and_nothing_for_the_first()
    {
        Windows(1);
        var kept = new byte[4 * 1024 * 1024];
        Windows(1);
        GC.KeepAlive(kept);

        var history = _metrics.History();

        Assert.Equal(0, history[0].Runtime.AllocatedBytes);
        Assert.Equal(0, history[0].Runtime.Gen0Collections);
        Assert.Equal(0.0, history[0].Runtime.GcPauseMs);
        Assert.InRange(history[1].Runtime.AllocatedBytes, kept.Length, kept.Length + 16 * 1024 * 1024);
        Assert.True(history[1].Runtime.HeapBytes >= kept.Length);
    }

    [Fact]
    public void Nobody_listening_means_no_breakdown_is_worked_out()
    {
        _systems.Add(new Spinning("Slow", spinMs: 2));

        Windows(3);

        Assert.All(_metrics.History(), sample => Assert.Empty(sample.Systems));
    }

    [Fact]
    public void Systems_that_share_a_name_are_one_entry_with_their_costs_added_up()
    {
        var group = new SystemGroup("Group");
        group.Add(new Spinning("Delta", spinMs: 2));
        _systems.Add(new Spinning("Delta", spinMs: 2));
        _systems.Add(new Spinning("Alone", spinMs: 3));
        _systems.Add(group);
        var heard = new List<ClientMetricsSample>();
        _metrics.Subscribe(heard.Add);

        Windows(2);

        // Neither Delta outweighs Alone by itself: only added up do they come first
        Assert.Equal(["Delta", "Alone"], heard[1].Systems.Select(system => system.Name));
        Assert.InRange(heard[1].Systems[0].MeanMs, 4.0, 40.0);
    }

    [Fact]
    public void The_breakdown_names_the_costliest_first_from_the_second_window_somebody_hears()
    {
        var group = new SystemGroup("Group");
        group.Add(new Spinning("Slow", spinMs: 4));
        _systems.Add(new Spinning("Quick", spinMs: 1));
        _systems.Add(group);
        var heard = new List<ClientMetricsSample>();
        _metrics.Subscribe(heard.Add);

        Windows(3);

        // The first only takes the totals the next is measured from
        Assert.Empty(heard[0].Systems);
        foreach (var sample in heard.Skip(1))
        {
            Assert.Equal(["Slow", "Quick"], sample.Systems.Select(system => system.Name));
            // Per frame, of the window's four, with a system that spins for at least as long as it says
            Assert.InRange(sample.Systems[0].MeanMs, 4.0, 40.0);
            Assert.InRange(sample.Systems[1].MeanMs, 1.0, 3.9);
        }
    }

    [Fact]
    public void The_breakdown_stops_at_the_named_few()
    {
        for (var i = 0; i < ClientMetrics.NamedSystems + 4; i++)
            _systems.Add(new Spinning($"System{i}", spinMs: 0));
        var heard = new List<ClientMetricsSample>();
        _metrics.Subscribe(heard.Add);

        Windows(2);

        Assert.Equal(ClientMetrics.NamedSystems, heard[1].Systems.Length);
        Assert.Equal(heard[1].Systems.OrderByDescending(system => system.MeanMs), heard[1].Systems);
    }

    [Fact]
    public void A_subscriber_arriving_later_starts_its_own_baseline_and_does_not_hear_what_ran_before_it()
    {
        _systems.Add(new Spinning("Slow", spinMs: 2));
        _metrics.Subscribe(_ => { }).Dispose();
        var earlier = _metrics.Subscribe(_ => { });
        Windows(2);
        earlier.Dispose();
        Windows(3);
        var heard = new List<ClientMetricsSample>();
        _metrics.Subscribe(heard.Add);

        Windows(2);

        Assert.Empty(heard[0].Systems);
        // Three windows of spinning went by unheard. Counted in, this would be near eight.
        Assert.InRange(Assert.Single(heard[1].Systems).MeanMs, 2.0, 5.0);
    }

    [Fact]
    public void Timing_is_switched_back_as_each_group_had_it_once_nobody_listens()
    {
        var timedBefore = new SystemGroup("TimedBefore");
        var untimedBefore = new SystemGroup("UntimedBefore");
        _systems.Add(timedBefore);
        _systems.Add(untimedBefore);
        timedBefore.SetMonitorPerf(true);
        var first = _metrics.Subscribe(_ => { });
        var second = _metrics.Subscribe(_ => { });

        Windows(1);
        Assert.True(_systems.MonitorPerf);
        Assert.True(untimedBefore.MonitorPerf);

        // One still listens, so the timing stays
        first.Dispose();
        Assert.True(untimedBefore.MonitorPerf);

        second.Dispose();
        Assert.False(_systems.MonitorPerf);
        Assert.False(untimedBefore.MonitorPerf);
        Assert.True(timedBefore.MonitorPerf);
    }

    [Fact]
    public void A_group_added_while_somebody_listens_is_timed_too_and_switched_back_with_the_rest()
    {
        var subscription = _metrics.Subscribe(_ => { });
        Windows(1);
        var late = new SystemGroup("Late");
        _systems.Add(late);
        Assert.False(late.MonitorPerf);

        Windows(1);
        Assert.True(late.MonitorPerf);

        subscription.Dispose();
        Assert.False(late.MonitorPerf);
    }

    [Fact]
    public void Service_timings_list_each_mod_with_its_services_the_costliest_first()
    {
        var timings = new ServiceTimings();
        IUpdatingService[] services = [new SpinningService(1), new BusyService(2), new IdleService(), new BusyService(5)];

        for (var frame = 0; frame < 4; frame++)
            timings.UpdateTimed(services, new UpdateTime(0.25f, frame));
        var mods = timings.Take(updates: 4);

        // The other assembly's two services cost seven a frame to this one's one
        Assert.Equal(["ReadyM.SDK.Tests.ExternalMod", "ReadyM.SDK.Tests"], mods.Select(mod => mod.Name));
        Assert.Equal([nameof(BusyService), nameof(BusyService)], mods[0].Services.Select(service => service.Name));
        Assert.InRange(mods[0].Services[0].MeanMs, 5.0, 20.0);
        Assert.InRange(mods[0].Services[1].MeanMs, 2.0, 4.9);
        Assert.Equal(mods[0].Services.Sum(service => service.MeanMs), mods[0].MeanMs, 9);

        // A service that ran is listed however little it took: it is there, and that it is cheap is worth seeing
        Assert.Equal([nameof(SpinningService), nameof(IdleService)], mods[1].Services.Select(service => service.Name));
        Assert.InRange(mods[1].Services[1].MeanMs, 0.0, 0.1);
    }

    [Fact]
    public void Service_timings_keep_the_longest_single_update_apart_from_the_mean()
    {
        var timings = new ServiceTimings();
        var hitching = new HitchingService(hitchOnUpdate: 3, hitchMs: 12);
        IUpdatingService[] services = [hitching];

        for (var frame = 0; frame < 8; frame++)
            timings.UpdateTimed(services, new UpdateTime(0.125f, frame));
        var service = Assert.Single(Assert.Single(timings.Take(updates: 8)).Services);

        // One update of twelve in eight: the mean barely moves, the longest says it
        Assert.InRange(service.MaxMs, 12.0, 60.0);
        Assert.InRange(service.MeanMs, 12.0 / 8, 12.0 / 8 + 1.0);
    }

    [Fact]
    public void Service_timings_start_over_once_taken()
    {
        var timings = new ServiceTimings();
        IUpdatingService[] services = [new HitchingService(hitchOnUpdate: 1, hitchMs: 8)];
        timings.UpdateTimed(services, new UpdateTime(0.25f, 0));
        Assert.InRange(Assert.Single(Assert.Single(timings.Take(updates: 1)).Services).MaxMs, 8.0, 40.0);

        Assert.Empty(timings.Take(updates: 1));

        // The longest is the window's own too, and not the longest ever: the hitch was in the window before
        timings.UpdateTimed(services, new UpdateTime(0.25f, 1));
        Assert.InRange(Assert.Single(Assert.Single(timings.Take(updates: 1)).Services).MaxMs, 0.0, 1.0);
    }

    [Fact]
    public void A_service_switched_off_is_neither_updated_nor_listed()
    {
        var timings = new ServiceTimings();
        var off = new BusyService(2);
        off.Switch.Set(false);
        var on = new BusyService(1);

        timings.UpdateTimed([off, on], new UpdateTime(0.25f, 0));
        var mod = Assert.Single(timings.Take(updates: 1));

        Assert.Equal(0, off.Updates);
        Assert.Equal(1, on.Updates);
        Assert.InRange(Assert.Single(mod.Services).MeanMs, 1.0, 1.9);
    }

    [Fact]
    public void Service_timings_nobody_wants_any_more_forget_the_part_window_they_held()
    {
        var timings = new ServiceTimings { Wanted = true };
        IUpdatingService[] services = [new BusyService(1)];

        timings.UpdateTimed(services, new UpdateTime(0.25f, 0));
        timings.Wanted = false;
        timings.Wanted = true;

        Assert.Empty(timings.Take(updates: 1));
    }

    [Fact]
    public void The_feed_shows_the_history_at_once_and_then_each_sample_as_it_closes()
    {
        _entities = 5;
        Windows(2);
        var shown = new List<(string Json, ClientMetricsBatch Batch)>();
        var feed = new ClientMetricsFeed(_metrics);

        feed.Open((json, batch) => shown.Add((json, batch)));
        Assert.True(feed.IsOpen);
        Assert.Equal(ClientMetricsBatch.History, Assert.Single(shown).Batch);
        Assert.Equal(2, JsonDocument.Parse(shown[0].Json).RootElement.GetArrayLength());

        Windows(1);
        Assert.Equal(2, shown.Count);
        Assert.Equal(ClientMetricsBatch.Live, shown[1].Batch);
        Assert.Equal(1, JsonDocument.Parse(shown[1].Json).RootElement.GetArrayLength());

        feed.Close();
        Assert.False(feed.IsOpen);
        Windows(1);
        Assert.Equal(2, shown.Count);
    }

    [Fact]
    public void Opening_an_open_feed_moves_it_to_the_new_display()
    {
        var first = 0;
        var second = 0;
        var feed = new ClientMetricsFeed(_metrics);
        feed.Open((_, _) => first++);
        feed.Open((_, _) => second++);

        Windows(1);

        // Each got its history, and only the second the sample
        Assert.Equal(1, first);
        Assert.Equal(2, second);
    }

    /// <summary>The page reads these names. Renaming one here without the page breaks it with no error anywhere.</summary>
    [Fact]
    public void The_feed_json_carries_the_names_the_page_reads()
    {
        _systems.Add(new Spinning("Slow", spinMs: 1));
        _metrics.RecordPing(40);
        string? live = null;
        new ClientMetricsFeed(_metrics).Open((json, batch) =>
        {
            if (batch == ClientMetricsBatch.Live)
                live = json;
        });

        Windows(2);

        var sample = JsonDocument.Parse(live!).RootElement[0];
        Assert.Equal(
            ["DurationSeconds", "Frames", "Ecs", "Rtt", "Runtime", "Entities", "Mods", "Systems"],
            sample.EnumerateObject().Select(property => property.Name));
        Assert.Equal(["Count", "PerSecond", "MeanMs", "P99Ms", "MaxMs"], Names(sample.GetProperty("Frames")));
        Assert.Equal(["Count", "MeanMs", "P99Ms", "MaxMs", "BusyPercent"], Names(sample.GetProperty("Ecs")));
        Assert.Equal(["Known", "LatestMs", "MeanMs", "P99Ms", "PacketLossPercent"], Names(sample.GetProperty("Rtt")));
        Assert.Equal(["HeapBytes", "AllocatedBytes", "GcPauseMs", "Gen0Collections", "Gen1Collections", "Gen2Collections"], Names(sample.GetProperty("Runtime")));
        Assert.Equal(["Name", "MeanMs", "AllocatedBytes"], Names(sample.GetProperty("Systems")[0]));
        Assert.Equal(4.0, sample.GetProperty("Frames").GetProperty("PerSecond").GetDouble(), 9);

        static IEnumerable<string> Names(JsonElement element) => element.EnumerateObject().Select(property => property.Name);
    }

    /// <summary>The mods' part of a sample only comes from a running client's loop, so this one is made by hand.</summary>
    [Fact]
    public void The_feed_json_carries_the_mods_and_their_services_by_the_names_the_page_reads()
    {
        var sample = new ClientMetricsSample(
            1.0, default, default, default, default, entities: 0,
            mods: [new ModSample("SomeMod", 0.75, [new ServiceSample("Shop", 0.5, 4.0), new ServiceSample("Guards", 0.25, 0.3)])],
            systems: []);
        string? history = null;

        new ClientMetricsFeed(new KeptMetrics(sample)).Open((json, _) => history = json);

        var mod = JsonDocument.Parse(history!).RootElement[0].GetProperty("Mods")[0];
        Assert.Equal(["Name", "MeanMs", "Services"], mod.EnumerateObject().Select(property => property.Name));
        Assert.Equal("SomeMod", mod.GetProperty("Name").GetString());
        Assert.Equal(0.75, mod.GetProperty("MeanMs").GetDouble());
        var service = mod.GetProperty("Services")[0];
        Assert.Equal(["Name", "MeanMs", "MaxMs"], service.EnumerateObject().Select(property => property.Name));
        Assert.Equal("Shop", service.GetProperty("Name").GetString());
        Assert.Equal(4.0, service.GetProperty("MaxMs").GetDouble());
    }

    private sealed class KeptMetrics(params ClientMetricsSample[] history) : IClientMetrics
    {
        public ClientMetricsSample[] History() => history;

        public IDisposable Subscribe(Action<ClientMetricsSample> onSample) => new Nothing();

        private sealed class Nothing : IDisposable
        {
            public void Dispose()
            {
            }
        }
    }

    private static void Spin(int ms)
    {
        var until = Stopwatch.GetTimestamp() + ms * Millisecond;
        while (Stopwatch.GetTimestamp() < until)
        {
        }
    }

    private sealed class Spinning(string name, int spinMs) : BaseSystem
    {
        public override string Name => name;

        protected override void OnUpdateGroup() => Spin(spinMs);
    }

    private sealed class SpinningService(int spinMs) : IUpdatingService
    {
        public ServiceSwitch Switch { get; } = new();

        public void Switched(bool enabled)
        {
        }

        public void Update(in UpdateTime time) => Spin(spinMs);
    }

    /// <summary>Quick but for one update, which takes <paramref name="hitchMs"/>.</summary>
    private sealed class HitchingService(int hitchOnUpdate, int hitchMs) : IUpdatingService
    {
        private int _updates;

        public ServiceSwitch Switch { get; } = new();

        public void Switched(bool enabled)
        {
        }

        public void Update(in UpdateTime time)
        {
            if (++_updates == hitchOnUpdate)
                Spin(hitchMs);
        }
    }

    private sealed class IdleService : IUpdatingService
    {
        public ServiceSwitch Switch { get; } = new();

        public void Switched(bool enabled)
        {
        }

        public void Update(in UpdateTime time)
        {
        }
    }
}
