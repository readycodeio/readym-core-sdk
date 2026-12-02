using System.Diagnostics;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Microsoft.Extensions.Logging;
using ReadyM.SDK.Archetypes.Core;
using ReadyM.SDK.Client.Systems;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Services;
using ReadyM.SDK.Tests.Client.Fixtures;
using ReadyM.SDK.Tests.ExternalMod;

namespace ReadyM.SDK.Tests.Client;

/// <summary>
/// What the resource monitor counts and when it writes its table, and that a loop updates its services the same
/// with it as without.
/// </summary>
/// <remarks>
/// On a clock, an allocation count and system times the test moves, so the numbers in a table are exact. How many
/// times a system ran is Friflo's own count.
/// </remarks>
public class ResourceMonitorTests : ClientSdkTest
{
    private const long TicksPerSecond = 10_000;

    /// <summary>50 frames a second.</summary>
    private const long TicksPerFrame = 200;

    private readonly FakeProbe _probe = new();
    private readonly FakeLogger _logger = new();
    private readonly SystemRoot _systems = new();
    private World _world;
    private int _frame;

    private ResourceMonitor CreateMonitor() => new(_logger, _probe) { Enabled = true };

    private ResourceMonitor CreateMonitor(TimeSpan interval) => new(_logger, _probe) { Enabled = true, Interval = interval };

    /// <summary>One frame of a loop that starts each on time, whatever the one before it cost.</summary>
    private void RunFrame(ResourceMonitor monitor, IReadOnlyList<IUpdatingService> services)
    {
        _probe.Now = _frame++ * TicksPerFrame;
        monitor.UpdateMeasured(services, new UpdateTime(0.02f, _frame * 0.02f), _systems);
    }

    private void UpdateSystems(int frames)
    {
        for (var frame = 0; frame < frames; frame++)
            _systems.Update(new UpdateTick(0.02f, 0f));
    }

    /// <summary>The client's own loop over the services this assembly declared, reading the test's clock.</summary>
    private SystemRoot CreateLoop()
    {
        Container.RegisterSingleton<ILogger>(_logger, replace: true);
        Container.RegisterSingleton<ResourceProbe>(_probe, replace: true);

        _world = Entities.Create<World>();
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
        var slow = new Slow(_probe);
        IUpdatingService[] services =
        [
            new Quick(_probe),
            slow,
            new Shopkeeping(() =>
            {
                _probe.Now += 2;
                _probe.Allocated += 64;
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
            mod services                           calls  avg ms/frame  max ms   share  alloc bytes
            ReadyM.SDK.Tests                                    0.4187           67.7%        4,096
              Slow                                   251        0.3187  5.0000   51.5%        4,096
              Quick                                  251        0.1000  0.1000   16.2%            0
            ReadyM.SDK.Tests.ExternalMod                        0.2000           32.3%       16,064
              Shopkeeping                            251        0.2000  0.2000   32.3%       16,064
            all mod services                                    0.6187          100.0%       20,160
            systems, top 0 of 0                    calls  avg ms/frame                  alloc bytes
            whole update, mod services included                 0.0000                            0
            """;

        Assert.Equal(expected.ReplaceLineEndings("\n"), Assert.Single(_logger.Logged));
    }

    [Fact]
    public void Nothing_is_logged_before_the_interval_is_over()
    {
        IUpdatingService[] services = [new Quick(_probe)];
        var monitor = CreateMonitor();

        for (var frame = 0; frame < 250; frame++)
            RunFrame(monitor, services);

        Assert.Empty(_logger.Logged);
    }

    [Fact]
    public void The_next_table_counts_from_the_one_before_it()
    {
        var slow = new Slow(_probe);
        IUpdatingService[] services = [slow];
        var monitor = CreateMonitor();

        for (var frame = 0; frame <= 500; frame++)
        {
            slow.Ticks = frame == 100 ? 50 : 3;
            slow.Bytes = frame == 100 ? 4096 : 0;

            RunFrame(monitor, services);
        }

        Assert.Equal(2, _logger.Logged.Count);
        Assert.StartsWith("Resource monitor: 5.00 s, 250 frames, average frame delta 20.00 ms\n", _logger.Logged[1]);
        Assert.Equal("Slow 250 0.3000 0.3000 100.0% 0", string.Join(' ', SplitCells(_logger.Logged[1], "  Slow")));
    }

    [Fact]
    public void The_interval_can_be_set()
    {
        IUpdatingService[] services = [new Quick(_probe)];
        var monitor = CreateMonitor(TimeSpan.FromSeconds(1));

        for (var frame = 0; frame <= 50; frame++)
            RunFrame(monitor, services);

        Assert.StartsWith("Resource monitor: 1.00 s, 51 frames", Assert.Single(_logger.Logged));
    }

    /// <summary>Its update returns at once, so the table counts no call of it.</summary>
    [Fact]
    public void A_service_switched_off_is_neither_updated_nor_counted()
    {
        var off = new Quick(_probe);
        off.Switch.Set(false);
        IUpdatingService[] services = [new Slow(_probe), off];
        var monitor = CreateMonitor();

        for (var frame = 0; frame <= 250; frame++)
            RunFrame(monitor, services);

        Assert.Equal(0, off.Updates);
        Assert.Equal("Quick 0 0.0000 0.0000 0.0% 0", string.Join(' ', SplitCells(Assert.Single(_logger.Logged), "  Quick")));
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

        _systems.Add(new Typed<int>(_probe, 1));
        _systems.Add(new Busy(_probe, 5));
        _systems.Add(nested);
        _systems.Add(new Monitoring(CreateMonitor()));

        for (var system = 0; system < 12; system++)
            nested.Add(new Idle());

        UpdateSystems(3);
        _probe.Now += 5 * TicksPerSecond;
        UpdateSystems(1);

        var lines = Assert.Single(_logger.Logged).Split('\n');
        var header = Array.FindIndex(lines, line => line.StartsWith("systems, top 10 of 15 "));

        Assert.NotEqual(-1, header);

        // Three updates of 5 ms each, over the four frames the monitor saw
        Assert.Equal("Busy 3 3.7500 0", string.Join(' ', SplitCells(lines[header + 1])));
        Assert.Equal("Typed<Int32> 3 0.7500 0", string.Join(' ', SplitCells(lines[header + 2])));
        Assert.StartsWith("whole update, mod services included ", lines[header + 11]);
        Assert.Equal(header + 12, lines.Length);
    }

    [Fact]
    public void The_next_table_counts_the_systems_from_the_one_before_it()
    {
        _systems.Add(new Busy(_probe, 5));
        _systems.Add(new Monitoring(CreateMonitor()));

        UpdateSystems(3);
        _probe.Now += 5 * TicksPerSecond;
        UpdateSystems(5);
        _probe.Now += 5 * TicksPerSecond;
        UpdateSystems(1);

        Assert.Equal(2, _logger.Logged.Count);
        Assert.StartsWith("Resource monitor: 5.00 s, 5 frames,", _logger.Logged[1]);
        Assert.Equal("Busy 5 5.0000 0", string.Join(' ', SplitCells(_logger.Logged[1], "Busy")));
    }

    /// <summary>
    /// The table is made and written inside the system that calls the monitor, and Friflo counts that under it and
    /// every group over it, in the frame the next table starts with.
    /// </summary>
    [Fact]
    public void The_next_table_leaves_out_what_writing_the_one_before_it_cost()
    {
        var monitoring = new Monitoring(CreateMonitor());
        _systems.Add(monitoring);
        _logger.Logging = () =>
        {
            _probe.Now += 1000;
            _probe.Allocated += 4096;
            _probe.Spend(monitoring, 1000, 4096);
            _probe.Spend(_systems, 1000, 4096);
        };

        UpdateSystems(3);
        _probe.Now += 5 * TicksPerSecond;
        UpdateSystems(5);
        _probe.Now += 5 * TicksPerSecond;
        UpdateSystems(1);

        Assert.Equal(2, _logger.Logged.Count);
        Assert.Equal("Monitoring 5 0.0000 0", string.Join(' ', SplitCells(_logger.Logged[1], "Monitoring")));
        Assert.Equal("0.0000 0", string.Join(' ', SplitCells(_logger.Logged[1], "whole update, mod services included")[5..]));
    }

    /// <summary>A class nested in a generic one is generic too, and its own name carries no arity to cut off.</summary>
    [Fact]
    public void A_system_nested_in_a_generic_class_is_listed_with_the_type_arguments()
    {
        _systems.Add(new Holding<int>.Held());
        _systems.Add(new Monitoring(CreateMonitor()));

        UpdateSystems(3);
        _probe.Now += 5 * TicksPerSecond;
        UpdateSystems(1);

        Assert.Empty(_logger.Errors);
        Assert.Equal("Held<Int32> 3", string.Join(' ', SplitCells(Assert.Single(_logger.Logged), "Held<Int32>")[..2]));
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
        Assert.Equal(0, _probe.ReadCount);
        Assert.Empty(_logger.Logged);
    }

    [Fact]
    public void A_loop_updates_its_services_the_same_while_the_monitor_is_on()
    {
        var root = CreateLoop();
        Container.Resolve<ResourceMonitor>().Enabled = true;

        root.Update(new UpdateTick(0.5f, 10f));
        root.Update(new UpdateTick(0.25f, 10.25f));
        _probe.Now += 5 * TicksPerSecond;
        root.Update(new UpdateTick(0.25f, 10.5f));

        var recording = Container.Resolve<Recording>();

        Assert.Equal(3, Container.Resolve<Counting>().Ticks);
        Assert.Equal(0.25f, recording.Last.DeltaTime);
        Assert.Equal(10.5f, recording.Last.Elapsed);
        Assert.Equal(2ul, recording.Last.Ticks);

        var table = Assert.Single(_logger.Logged);

        Assert.StartsWith("Resource monitor: 5.00 s, 3 frames, average frame delta 333.33 ms\n", table);
        Assert.Equal("Counting 3", string.Join(' ', SplitCells(table, "  Counting")[..2]));
        Assert.Equal("Mod systems 1", string.Join(' ', SplitCells(table, "Mod systems")[..3]));
    }

    /// <summary>
    /// Outside a world Friflo goes on timing the other systems while no service is updated: a table after it would
    /// share that time out over the frames before it.
    /// </summary>
    [Fact]
    public void A_loop_starts_measuring_anew_after_mod_systems_stopped()
    {
        var root = CreateLoop();
        var monitor = Container.Resolve<ResourceMonitor>();
        monitor.Enabled = true;

        root.Update(new UpdateTick(0.02f, 1f));
        root.Update(new UpdateTick(0.02f, 1.02f));
        Store.GetEntityByRawEntity(EntityHandle.Of(_world).RawEntity).DeleteEntity();
        ModSystems.Refresh(Entities);
        _probe.Now += 60 * TicksPerSecond;
        root.Update(new UpdateTick(0.02f, 61f));

        Assert.False(root.MonitorPerf);

        Entities.Create<World>();
        ModSystems.Refresh(Entities);
        root.Update(new UpdateTick(0.02f, 61.02f));
        _probe.Now += 5 * TicksPerSecond;
        root.Update(new UpdateTick(0.02f, 66f));

        Assert.StartsWith("Resource monitor: 5.00 s, 2 frames,", Assert.Single(_logger.Logged));
    }

    /// <summary>The services before it have run, the ones after it have not, and the caller gets the exception itself.</summary>
    [Fact]
    public void A_service_that_throws_ends_the_frame_as_it_does_without_the_monitor()
    {
        var before = new Quick(_probe);
        var after = new Quick(_probe);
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
        var quick = new Quick(_probe);
        IUpdatingService[] services = [quick];
        var monitor = CreateMonitor();
        _logger.Failure = new InvalidOperationException("no room for a table");

        for (var frame = 0; frame <= 250; frame++)
            RunFrame(monitor, services);

        Assert.False(monitor.Enabled);
        Assert.Equal(251, quick.Updates);
        Assert.Same(_logger.Failure, Assert.Single(_logger.Errors));
        Assert.Empty(_logger.Logged);
        Assert.False(_systems.MonitorPerf);
    }

    /// <summary>On the game's own readings and the list the client's loop hands over.</summary>
    [Fact]
    public void Measuring_a_frame_allocates_nothing()
    {
        List<IUpdatingService> services = [new Quick(_probe), new Slow(_probe)];
        var monitor = new ResourceMonitor(_logger, new ResourceProbe()) { Enabled = true };
        var moment = new UpdateTime(0.02f, 1f);

        for (var frame = 0; frame < 100; frame++)
            monitor.UpdateMeasured(services, in moment, _systems);

        var before = GC.GetAllocatedBytesForCurrentThread();

        for (var frame = 0; frame < 1000; frame++)
            monitor.UpdateMeasured(services, in moment, _systems);

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Empty(_logger.Logged);
    }

    [Fact]
    public void The_readings_of_a_game_are_the_stopwatch_what_the_thread_allocated_and_what_friflo_counted()
    {
        var probe = new ResourceProbe();
        var system = new Idle();
        _systems.Add(system);
        _systems.SetMonitorPerf(true);

        var allocated = probe.GetAllocatedBytes();
        var timestamp = probe.GetTimestamp();
        var bytes = new byte[100_000];
        UpdateSystems(2);

        Assert.True(probe.GetAllocatedBytes() - allocated >= bytes.Length);
        Assert.True(probe.GetTimestamp() >= timestamp);
        Assert.Equal(Stopwatch.Frequency, probe.TimestampFrequency);
        Assert.Equal(2, probe.ReadSystem(system).Calls);
    }

    /// <summary>The cells of the table's row that starts with <paramref name="start"/>.</summary>
    private static string[] SplitCells(string table, string start)
        => SplitCells(Assert.Single(table.Split('\n'), line => line.StartsWith(start + " ")));

    private static string[] SplitCells(string row) => row.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>A clock, an allocation count and system times that only move when a test moves them.</summary>
    private sealed class FakeProbe : ResourceProbe
    {
        private readonly Dictionary<BaseSystem, SystemReading> _systems = [];

        public long Now;
        public long Allocated;
        public int ReadCount;

        public override long TimestampFrequency => TicksPerSecond;

        public override long GetTimestamp()
        {
            ReadCount++;
            return Now;
        }

        public override long GetAllocatedBytes()
        {
            ReadCount++;
            return Allocated;
        }

        /// <summary>What the test said each system spent, and Friflo's count of its updates.</summary>
        public override SystemReading ReadSystem(BaseSystem system)
            => _systems.GetValueOrDefault(system) with { Calls = system.Perf.UpdateCount };

        public void Spend(BaseSystem system, long ticks, long bytes = 0)
        {
            var spent = _systems.GetValueOrDefault(system);
            _systems[system] = spent with { Ticks = spent.Ticks + ticks, Bytes = spent.Bytes + bytes };
        }
    }

    /// <summary>A service whose update costs what the test says, a tenth of a millisecond a tick.</summary>
    private abstract class Costing(FakeProbe probe) : IUpdatingService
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
            probe.Now += Ticks;
            probe.Allocated += Bytes;
        }
    }

    private sealed class Quick(FakeProbe probe) : Costing(probe);

    private sealed class Slow(FakeProbe probe) : Costing(probe);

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

        protected override void OnUpdateGroup() => monitor.UpdateMeasured(_services, new UpdateTime(Tick.deltaTime, Tick.time), this);
    }

    private sealed class Idle : BaseSystem;

    /// <summary>A system that spends what the test says on each update, in milliseconds.</summary>
    private class Busy(FakeProbe probe, int milliseconds) : BaseSystem
    {
        protected override void OnUpdateGroup() => probe.Spend(this, milliseconds * TicksPerSecond / 1000);
    }

    private sealed class Typed<T>(FakeProbe probe, int milliseconds) : Busy(probe, milliseconds);

    private static class Holding<T>
    {
        public sealed class Held : BaseSystem;
    }

    /// <summary>The log the monitor writes to: its tables, and what it reports as gone wrong.</summary>
    private sealed class FakeLogger : ILogger
    {
        public List<string> Logged { get; } = [];

        public List<Exception?> Errors { get; } = [];

        /// <summary>Set to have the writing of a table fail with it.</summary>
        public Exception? Failure { get; set; }

        /// <summary>Runs as a table is written, as its cost would.</summary>
        public Action? Logging { get; set; }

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

            Logging?.Invoke();
            Logged.Add(formatter(state, exception));
        }
    }
}
