using System.Diagnostics;
using ReadyM.Api.Multiplayer.Metrics;
using ReadyM.Relay.Server.Sdk.Interop;
using ReadyM.SDK.Server.Systems;
using ReadyM.SDK.Services;
using ReadyM.SDK.TestHarness;
using ReadyM.SDK.Tests.ExternalMod;

namespace ReadyM.SDK.Tests.Server;

/// <summary>
/// What the mods' services cost on a server, on its way from the runtime the mods run in to the server's own:
/// timed only while the server reads, posted a window at a time, and read back as it was posted.
/// </summary>
public class ModTimingsTests : IDisposable
{
    private static readonly long Second = Stopwatch.Frequency;

    private readonly ModTimingsBoard _board = new(new FailOnErrorLogger<ModTimingsBoard>());
    private readonly TestClock _clock = new();
    private readonly WatchedServiceUpdates _updates;
    private readonly BusyService _service;
    private readonly IUpdatingService[] _services;
    private readonly byte[] _buffer = new byte[4096];
    private long _now = 500 * Stopwatch.Frequency;

    public ModTimingsTests()
    {
        _updates = new WatchedServiceUpdates(_board, new FailOnErrorLogger(), _clock);
        _service = new BusyService(_clock.Spend, 2);
        _services = [_service];
    }

    public void Dispose() => _board.Dispose();

    /// <summary>Four updates, a quarter of a second apart: a window's worth.</summary>
    private void UpdateForASecond()
    {
        for (var i = 0; i < 4; i++)
        {
            _now += Second / 4;
            _updates.Update(_services, new UpdateTime(0.25f, 0), _now);
        }
    }

    /// <summary>The server's first read, and the update that finds it: a window runs from there.</summary>
    private void StartWatching()
    {
        Read();
        _updates.Update(_services, new UpdateTime(0.25f, 0), _now);
    }

    private ModSample[] Read() => ModTimingsBoard.Parse(_buffer.AsSpan(0, _board.Read(_buffer, _now)));

    [Fact]
    public void Nothing_is_timed_or_posted_until_the_server_reads()
    {
        UpdateForASecond();
        UpdateForASecond();

        Assert.Equal(8, _service.Updates);
        Assert.False(_board.IsWatched(_now));
        Assert.Empty(Read());
    }

    [Fact]
    public void A_watched_second_is_posted_as_one_window_of_what_each_service_cost()
    {
        StartWatching();
        UpdateForASecond();

        var mod = Assert.Single(Read());

        Assert.Equal("ReadyM.SDK.Tests.ExternalMod", mod.Name);
        var service = Assert.Single(mod.Services);
        Assert.Equal(nameof(BusyService), service.Name);
        // Per update of the loop, over the window's five, each of which kept it busy two milliseconds
        Assert.Equal(2.0, service.MeanMs, 9);
        Assert.Equal(2.0, service.MaxMs, 9);
        Assert.Equal(service.MeanMs, mod.MeanMs, 9);
    }

    [Fact]
    public void A_window_is_only_posted_once_its_second_is_over()
    {
        StartWatching();
        _now += Second / 4;
        _updates.Update(_services, new UpdateTime(0.25f, 0), _now);
        _now += Second / 2;
        _updates.Update(_services, new UpdateTime(0.25f, 0), _now);

        Assert.Empty(Read());
    }

    [Fact]
    public void What_is_read_stays_until_the_next_window_replaces_it()
    {
        StartWatching();
        UpdateForASecond();

        var first = Read();
        var again = Read();

        Assert.Single(first);
        Assert.Equal(first[0].MeanMs, Assert.Single(again).MeanMs);
    }

    [Fact]
    public void A_server_that_stops_reading_stops_the_timing_and_is_not_handed_an_old_window_later()
    {
        StartWatching();
        UpdateForASecond();
        Assert.Single(Read());

        // No read for longer than the lease, with the services updating all the while
        for (var second = 0; second < 5; second++)
            UpdateForASecond();
        Assert.False(_board.IsWatched(_now));

        // The first read back finds nothing: what was posted described a second long gone
        Assert.Empty(Read());

        // And the window after it holds its own five updates, not the twenty that ran unwatched
        _updates.Update(_services, new UpdateTime(0.25f, 0), _now);
        UpdateForASecond();
        var service = Assert.Single(Assert.Single(Read()).Services);
        Assert.Equal(2.0, service.MeanMs, 9);
    }

    [Fact]
    public void A_part_window_cut_off_by_the_server_leaving_is_not_carried_into_the_next()
    {
        var slowOnce = new SlowOnce(_clock, milliseconds: 12);
        IUpdatingService[] services = [slowOnce];
        Read();
        _updates.Update(services, new UpdateTime(0.25f, 0), _now);
        Assert.Equal(1, slowOnce.Updates);

        // The server goes before the window with the slow update in it is over
        _now += ModTimingsBoard.Lease + Second;
        _updates.Update(services, new UpdateTime(0.25f, 0), _now);
        Read();
        for (var i = 0; i < 5; i++)
        {
            _updates.Update(services, new UpdateTime(0.25f, 0), _now);
            _now += Second / 4;
        }

        var service = Assert.Single(Assert.Single(Read()).Services);
        Assert.Equal(0.0, service.MaxMs, 9);
    }

    [Fact]
    public void One_late_read_does_not_stop_the_timing()
    {
        StartWatching();
        UpdateForASecond();
        UpdateForASecond();

        Assert.True(_board.IsWatched(_now));
        Assert.Single(Read());
    }

    [Fact]
    public void A_buffer_too_small_is_told_the_size_it_needs_and_gets_nothing()
    {
        _board.Post([new ModSample("SomeMod", 0.75, [new ServiceSample("Shop", 0.5, 4.0)])]);
        var small = new byte[8];

        var needed = _board.Read(small, _now);

        Assert.True(needed < 0);
        Assert.All(small, value => Assert.Equal(0, value));
        Assert.Equal(-needed, _board.Read(new byte[-needed], _now));
    }

    [Fact]
    public void What_is_posted_is_read_back_as_it_was()
    {
        _board.Post([
            new ModSample("SomeMod", 0.75, [new ServiceSample("Shop", 0.5, 4.0), new ServiceSample("Guards", 0.25, 0.3)]),
            new ModSample("Other", 0.125, [new ServiceSample("Weather", 0.125, 0.2)]),
        ]);

        var mods = Read();

        Assert.Equal(["SomeMod", "Other"], mods.Select(mod => mod.Name));
        Assert.Equal(0.75, mods[0].MeanMs);
        Assert.Equal(["Shop", "Guards"], mods[0].Services.Select(service => service.Name));
        Assert.Equal(0.5, mods[0].Services[0].MeanMs);
        Assert.Equal(4.0, mods[0].Services[0].MaxMs);
        Assert.Equal(0.3, mods[0].Services[1].MaxMs);
        Assert.Equal("Weather", Assert.Single(mods[1].Services).Name);
    }

    /// <summary>Slow on its first update only.</summary>
    private sealed class SlowOnce(TestClock clock, int milliseconds) : IUpdatingService
    {
        public ServiceSwitch Switch { get; } = new();

        public int Updates { get; private set; }

        public void Switched(bool enabled)
        {
        }

        public void Update(in UpdateTime time)
        {
            if (Updates++ > 0)
                return;

            clock.Spend(milliseconds);
        }
    }
}
