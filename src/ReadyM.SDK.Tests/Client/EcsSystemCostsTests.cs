using System.Diagnostics;
using Friflo.Engine.ECS.Systems;
using ReadyM.Api.Multiplayer.Metrics;

namespace ReadyM.SDK.Tests.Client;

/// <summary>The ECS's own totals as a source of what systems cost: which systems it reads, and its timing switch.</summary>
public class EcsSystemCostsTests
{
    private readonly SystemRoot _root = new();

    [Fact]
    public void Every_system_under_the_root_is_read_with_what_the_ecs_measured_but_the_groups_and_the_skipped()
    {
        var group = new SystemGroup("Group");
        group.Add(new Busy("Nested"));
        _root.Add(new Busy("Top"));
        _root.Add(new Busy("Skipped"));
        _root.Add(group);
        var costs = new EcsSystemCosts(_root, system => system.Name == "Skipped");
        costs.Read([]);

        _root.Update(default);
        var totals = new List<SystemTotal>();
        costs.Read(totals);

        Assert.Equal(["Top", "Nested"], totals.Select(total => total.Name));
        // The ECS's own clock: only that it measured something, since how much is the machine's
        Assert.All(totals, total => Assert.True(total.Ticks > 0, $"{total.Name} has no time"));
    }

    [Fact]
    public void Reading_times_every_group_and_stopping_puts_back_what_each_had()
    {
        var timedBefore = new SystemGroup("TimedBefore");
        var untimedBefore = new SystemGroup("UntimedBefore");
        _root.Add(timedBefore);
        _root.Add(untimedBefore);
        timedBefore.SetMonitorPerf(true);
        var costs = new EcsSystemCosts(_root, _ => false);

        costs.Read([]);
        Assert.True(_root.MonitorPerf);
        Assert.True(untimedBefore.MonitorPerf);

        costs.Stop();
        Assert.False(_root.MonitorPerf);
        Assert.False(untimedBefore.MonitorPerf);
        Assert.True(timedBefore.MonitorPerf);
    }

    [Fact]
    public void A_group_added_after_a_read_is_timed_by_the_next_and_put_back_with_the_rest()
    {
        var costs = new EcsSystemCosts(_root, _ => false);
        costs.Read([]);
        var late = new SystemGroup("Late");
        _root.Add(late);
        Assert.False(late.MonitorPerf);

        costs.Read([]);
        Assert.True(late.MonitorPerf);

        costs.Stop();
        Assert.False(late.MonitorPerf);
    }

    /// <summary>Busy for a millisecond, so the ECS's clock always sees it.</summary>
    private sealed class Busy(string name) : BaseSystem
    {
        public override string Name => name;

        protected override void OnUpdateGroup()
        {
            var until = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 1000;
            while (Stopwatch.GetTimestamp() < until)
            {
            }
        }
    }
}
