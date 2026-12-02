using System.Diagnostics;
using System.Globalization;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Microsoft.Extensions.Logging;
using ReadyM.SDK.Archetypes.Core;
using ReadyM.SDK.Client.Systems;
using ReadyM.SDK.Services;
using ReadyM.SDK.Tests.Client.Fixtures;
using ReadyM.SDK.Tests.ExternalMod;

namespace ReadyM.SDK.Tests.Client;

/// <summary>
/// What the resource monitor counts and when it writes its table, and that a loop updates its services the same
/// with it as without.
/// </summary>
/// <remarks>
/// On a clock and an allocation count the test moves, so the numbers in a table are exact. Friflo times its systems
/// on the real clock, so a test with systems in it checks their order and their counts, and of their times a bound.
/// </remarks>
public class ResourceMonitorTests : ClientSdkTest
{
    private const long TicksPerSecond = 10_000;

    /// <summary>50 frames a second.</summary>
    private const long TicksPerFrame = 200;

    private readonly Readings _readings = new();
    private readonly Tables _tables = new();
    private readonly SystemRoot _systems = new();
    private int _frame;

    private ResourceMonitor CreateMonitor() => new(_tables, _readings) { Enabled = true };

    private ResourceMonitor CreateMonitor(TimeSpan interval)
        => new(_tables, _readings) { Enabled = true, Interval = interval };

    /// <summary>One frame of a loop that starts each on time, whatever the one before it cost.</summary>
    private void RunFrame(ResourceMonitor monitor, IReadOnlyList<IUpdatingService> services)
    {
        _readings.Now = _frame++ * TicksPerFrame;
        monitor.UpdateMeasured(services, new UpdateTime(0.02f, _frame * 0.02f), _systems);
    }

    /// <summary>The client's own loop over the services this assembly declared, reading the test's clock.</summary>
    private SystemRoot CreateLoop()
    {
        Container.RegisterSingleton<ILogger>(_tables, replace: true);
        Container.RegisterSingleton<ResourceProbe>(_readings, replace: true);

        Entities.Create<World>();
        ModSystems.Refresh(Entities);

        var root = new SystemRoot(Store);
        root.Add(new ModSystemUpdates(Container));
        return root;
    }

    // -- the table ---------------------------------------------------------------------------------

    /// <summary>
    /// Five seconds at 50 frames a second. One service costs 0.3 ms and once 5 ms, one 0.1 ms, and one of another
    /// assembly 0.2 ms and 64 bytes, every frame.
    /// </summary>
    [Fact]
    public void A_table_lists_each_service_under_its_mod_with_the_most_expensive_first()
    {
        var slow = new Slow(_readings);
        IUpdatingService[] services =
        [
            new Quick(_readings),
            slow,
            new Shopkeeping(() =>
            {
                _readings.Now += 2;
                _readings.Allocated += 64;
            }),
        ];
        var monitor = CreateMonitor();

        for (var frame = 0; frame <= 250; frame++)
        {
            slow.Ticks = frame == 100 ? 50 : 3;
            slow.Bytes = frame == 100 ? 4096 : 0;

            RunFrame(monitor, services);
        }

        var expected = """
            Resource monitor: 5.00 s, 251 frames, average frame delta 20.00 ms
            mod services                           calls  avg ms/frame    max ms   share  alloc bytes
            ReadyM.SDK.Tests                                    0.4187             67.7%        4,096
              Slow                                   251        0.3187    5.0000   51.5%        4,096
              Quick                                  251        0.1000    0.1000   16.2%            0
            ReadyM.SDK.Tests.ExternalMod                        0.2000             32.3%       16,064
              Shopkeeping                            251        0.2000    0.2000   32.3%       16,064
            all mod services                                    0.6187            100.0%       20,160
            systems, top 0 of 0                    calls  avg ms/frame                    alloc bytes
            whole update, mod services included                 0.0000                              0
            """;

        Assert.Equal(expected.ReplaceLineEndings("\n"), Assert.Single(_tables.Logged));
    }

    [Fact]
    public void Nothing_is_logged_before_the_interval_is_over()
    {
        IUpdatingService[] services = [new Quick(_readings)];
        var monitor = CreateMonitor();

        for (var frame = 0; frame < 250; frame++)
            RunFrame(monitor, services);

        Assert.Empty(_tables.Logged);
    }

    [Fact]
    public void The_next_table_counts_from_the_one_before_it()
    {
        var slow = new Slow(_readings);
        IUpdatingService[] services = [slow];
        var monitor = CreateMonitor();

        for (var frame = 0; frame <= 500; frame++)
        {
            slow.Ticks = frame == 100 ? 50 : 3;
            slow.Bytes = frame == 100 ? 4096 : 0;

            RunFrame(monitor, services);
        }

        Assert.Equal(2, _tables.Logged.Count);
        Assert.StartsWith("Resource monitor: 5.00 s, 250 frames, average frame delta 20.00 ms\n", _tables.Logged[1]);
        Assert.Equal("Slow 250 0.3000 0.3000 100.0% 0", string.Join(' ', SplitCells(_tables.Logged[1], "  Slow")));
    }

    [Fact]
    public void The_interval_can_be_set()
    {
        IUpdatingService[] services = [new Quick(_readings)];
        var monitor = CreateMonitor(TimeSpan.FromSeconds(1));

        for (var frame = 0; frame <= 50; frame++)
            RunFrame(monitor, services);

        Assert.StartsWith("Resource monitor: 1.00 s, 51 frames", Assert.Single(_tables.Logged));
    }

    // -- the systems -------------------------------------------------------------------------------

    /// <summary>
    /// Fifteen systems, twelve of them in a group of their own, which Friflo times only once it is told to. The
    /// first frame starts the measuring from inside the loop, so the systems ahead of the monitor count three.
    /// </summary>
    [Fact]
    public void A_table_lists_the_ten_systems_that_took_longest()
    {
        var nested = new SystemGroup("Nested");

        _systems.Add(new Typed<int>(1));
        _systems.Add(new Busy(5));
        _systems.Add(nested);
        _systems.Add(new Monitoring(CreateMonitor()));

        for (var system = 0; system < 12; system++)
            nested.Add(new Idle());

        for (var frame = 0; frame < 3; frame++)
            _systems.Update(new UpdateTick(0.02f, 0f));

        _readings.Now += 5 * TicksPerSecond;
        _systems.Update(new UpdateTick(0.02f, 0f));

        var lines = Assert.Single(_tables.Logged).Split('\n');
        var header = Array.FindIndex(lines, line => line.StartsWith("systems, top 10 of 15 "));

        Assert.NotEqual(-1, header);
        Assert.Equal("Busy 3", string.Join(' ', SplitCells(lines[header + 1])[..2]));

        // Three updates of at least 5 ms each, over the four frames the monitor saw
        Assert.InRange(double.Parse(SplitCells(lines[header + 1])[2], CultureInfo.InvariantCulture), 3.75, 1000);
        Assert.Equal("Typed<Int32> 3", string.Join(' ', SplitCells(lines[header + 2])[..2]));
        Assert.StartsWith("whole update, mod services included ", lines[header + 11]);
        Assert.Equal(header + 12, lines.Length);
    }

    /// <summary>A class nested in a generic one is generic too, and its own name carries no arity to cut off.</summary>
    [Fact]
    public void A_system_nested_in_a_generic_class_is_listed_with_the_type_arguments()
    {
        _systems.Add(new Holding<int>.Held());
        _systems.Add(new Monitoring(CreateMonitor()));

        for (var frame = 0; frame < 3; frame++)
            _systems.Update(new UpdateTick(0.02f, 0f));

        _readings.Now += 5 * TicksPerSecond;
        _systems.Update(new UpdateTick(0.02f, 0f));

        Assert.Empty(_tables.Errors);
        Assert.Equal("Held<Int32> 3", string.Join(' ', SplitCells(Assert.Single(_tables.Logged), "Held<Int32>")[..2]));
    }

    [Fact]
    public void Turning_it_off_stops_the_timing_of_systems_it_started()
    {
        var nested = new SystemGroup("Nested");
        _systems.Add(nested);
        var monitor = CreateMonitor();

        RunFrame(monitor, []);

        Assert.True(_systems.MonitorPerf);
        Assert.True(nested.MonitorPerf);

        monitor.Enabled = false;

        Assert.False(_systems.MonitorPerf);
        Assert.False(nested.MonitorPerf);
    }

    [Fact]
    public void Turning_it_off_leaves_systems_timed_that_were_timed_before()
    {
        _systems.SetMonitorPerf(true);
        var monitor = CreateMonitor();

        RunFrame(monitor, []);
        monitor.Enabled = false;

        Assert.True(_systems.MonitorPerf);
    }

    /// <summary>Friflo sets a group and every group under it at once, so each one is put back by itself.</summary>
    [Fact]
    public void Turning_it_off_leaves_each_group_timed_or_not_as_it_was()
    {
        var timed = new SystemGroup("Timed");
        var untimed = new SystemGroup("Untimed");
        var timedInUntimed = new SystemGroup("Timed in untimed");

        _systems.Add(timed);
        _systems.Add(untimed);
        untimed.Add(timedInUntimed);
        timed.SetMonitorPerf(true);
        timedInUntimed.SetMonitorPerf(true);
        var monitor = CreateMonitor();

        RunFrame(monitor, []);

        Assert.True(untimed.MonitorPerf);

        monitor.Enabled = false;

        Assert.False(_systems.MonitorPerf);
        Assert.True(timed.MonitorPerf);
        Assert.False(untimed.MonitorPerf);
        Assert.True(timedInUntimed.MonitorPerf);
    }

    [Fact]
    public void Turning_it_off_stops_the_timing_of_a_group_under_a_timed_one()
    {
        var untimed = new SystemGroup("Untimed");

        _systems.SetMonitorPerf(true);
        _systems.Add(untimed);
        var monitor = CreateMonitor();

        RunFrame(monitor, []);
        monitor.Enabled = false;

        Assert.True(_systems.MonitorPerf);
        Assert.False(untimed.MonitorPerf);
    }

    // -- the loop ----------------------------------------------------------------------------------

    [Fact]
    public void A_loop_takes_no_reading_while_the_monitor_is_off()
    {
        var root = CreateLoop();

        root.Update(new UpdateTick(0.5f, 10f));
        root.Update(new UpdateTick(0.25f, 10.25f));

        Assert.Equal(2, Container.Resolve<Counting>().Ticks);
        Assert.Equal(0, _readings.Taken);
        Assert.Empty(_tables.Logged);
    }

    [Fact]
    public void A_loop_updates_its_services_the_same_while_the_monitor_is_on()
    {
        var root = CreateLoop();
        Container.Resolve<ResourceMonitor>().Enabled = true;

        root.Update(new UpdateTick(0.5f, 10f));
        root.Update(new UpdateTick(0.25f, 10.25f));
        _readings.Now += 5 * TicksPerSecond;
        root.Update(new UpdateTick(0.25f, 10.5f));

        var recording = Container.Resolve<Recording>();

        Assert.Equal(3, Container.Resolve<Counting>().Ticks);
        Assert.Equal(0.25f, recording.Last.DeltaTime);
        Assert.Equal(10.5f, recording.Last.Elapsed);
        Assert.Equal(2ul, recording.Last.Ticks);

        var table = Assert.Single(_tables.Logged);

        Assert.StartsWith("Resource monitor: 5.00 s, 3 frames, average frame delta 333.33 ms\n", table);
        Assert.Equal("Counting 3", string.Join(' ', SplitCells(table, "  Counting")[..2]));
        Assert.Equal("Mod systems 1", string.Join(' ', SplitCells(table, "Mod systems")[..3]));
    }

    /// <summary>The services before it have run, the ones after it have not, and the caller gets the exception itself.</summary>
    [Fact]
    public void A_service_that_throws_ends_the_frame_as_it_does_without_the_monitor()
    {
        var before = new Quick(_readings);
        var after = new Quick(_readings);
        var failure = new InvalidOperationException("broken");
        IUpdatingService[] services = [before, new Failing(failure), after];
        var monitor = CreateMonitor();

        var thrown = Assert.Throws<InvalidOperationException>(() => RunFrame(monitor, services));

        Assert.Same(failure, thrown);
        Assert.Equal(1, before.Updates);
        Assert.Equal(0, after.Updates);
    }

    /// <summary>
    /// The frame it happens in ends as any other, and there is no second try: the table would fail the same way
    /// every frame from then on.
    /// </summary>
    [Fact]
    public void A_table_that_cannot_be_written_turns_the_monitor_off()
    {
        var quick = new Quick(_readings);
        IUpdatingService[] services = [quick];
        var monitor = CreateMonitor();
        _tables.Failure = new InvalidOperationException("no room for a table");

        for (var frame = 0; frame <= 250; frame++)
            RunFrame(monitor, services);

        Assert.False(monitor.Enabled);
        Assert.Equal(251, quick.Updates);
        Assert.Same(_tables.Failure, Assert.Single(_tables.Errors));
        Assert.Empty(_tables.Logged);
        Assert.False(_systems.MonitorPerf);
    }

    [Fact]
    public void Measuring_a_frame_allocates_nothing()
    {
        IUpdatingService[] services = [new Quick(_readings), new Slow(_readings)];
        var monitor = CreateMonitor();
        var moment = new UpdateTime(0.02f, 1f);

        for (var frame = 0; frame < 100; frame++)
            monitor.UpdateMeasured(services, in moment, _systems);

        var before = GC.GetAllocatedBytesForCurrentThread();

        for (var frame = 0; frame < 1000; frame++)
            monitor.UpdateMeasured(services, in moment, _systems);

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Empty(_tables.Logged);
    }

    [Fact]
    public void The_readings_of_a_game_are_the_stopwatch_and_what_the_thread_allocated()
    {
        var probe = new ResourceProbe();

        var allocated = probe.GetAllocatedBytes();
        var timestamp = probe.GetTimestamp();
        var bytes = new byte[100_000];

        Assert.True(probe.GetAllocatedBytes() - allocated >= bytes.Length);
        Assert.True(probe.GetTimestamp() >= timestamp);
        Assert.Equal(Stopwatch.Frequency, probe.TimestampFrequency);
    }

    /// <summary>The cells of the table's row that starts with <paramref name="start"/>.</summary>
    private static string[] SplitCells(string table, string start)
        => SplitCells(Assert.Single(table.Split('\n'), line => line.StartsWith(start + " ")));

    private static string[] SplitCells(string row) => row.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>A clock and an allocation count that only move when a test moves them.</summary>
    private sealed class Readings : ResourceProbe
    {
        public long Now;
        public long Allocated;
        public int Taken;

        public override long TimestampFrequency => TicksPerSecond;

        public override long GetTimestamp()
        {
            Taken++;
            return Now;
        }

        public override long GetAllocatedBytes()
        {
            Taken++;
            return Allocated;
        }
    }

    /// <summary>A service whose update costs what the test says, a tenth of a millisecond a tick.</summary>
    private abstract class Costing(Readings readings) : IUpdatingService
    {
        public long Ticks = 1;
        public long Bytes;
        public int Updates;

        public ServiceSwitch Switch { get; } = new();

        public void Switched(bool enabled)
        {
        }

        public void Update(in UpdateTime time)
        {
            Updates++;
            readings.Now += Ticks;
            readings.Allocated += Bytes;
        }
    }

    private sealed class Quick(Readings readings) : Costing(readings);

    private sealed class Slow(Readings readings) : Costing(readings);

    private sealed class Failing(Exception failure) : IUpdatingService
    {
        public ServiceSwitch Switch { get; } = new();

        public void Switched(bool enabled)
        {
        }

        public void Update(in UpdateTime time) => throw failure;
    }

    /// <summary>Stands where the client's updates system does: the monitor is updated from inside the loop it reads.</summary>
    private sealed class Monitoring(ResourceMonitor monitor) : BaseSystem
    {
        private readonly IUpdatingService[] _services = [];

        protected override void OnUpdateGroup()
            => monitor.UpdateMeasured(_services, new UpdateTime(Tick.deltaTime, Tick.time), SystemRoot);
    }

    private sealed class Idle : BaseSystem;

    private class Busy(int milliseconds) : BaseSystem
    {
        protected override void OnUpdateGroup()
        {
            var until = Stopwatch.GetTimestamp() + milliseconds * Stopwatch.Frequency / 1000;

            while (Stopwatch.GetTimestamp() < until)
            {
            }
        }
    }

    private sealed class Typed<T>(int milliseconds) : Busy(milliseconds);

    private static class Holding<T>
    {
        public sealed class Held : BaseSystem;
    }

    /// <summary>The log the monitor writes to: its tables, and what it reports as gone wrong.</summary>
    private sealed class Tables : ILogger
    {
        public List<string> Logged { get; } = [];

        public List<Exception?> Errors { get; } = [];

        /// <summary>Set to have the writing of a table fail with it.</summary>
        public Exception? Failure { get; set; }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Error)
                Errors.Add(exception);

            if (logLevel != LogLevel.Information)
                return;

            if (Failure is not null)
                throw Failure;

            Logged.Add(formatter(state, exception));
        }
    }
}
