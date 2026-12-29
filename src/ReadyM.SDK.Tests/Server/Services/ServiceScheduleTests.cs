using ReadyM.SDK.Server;
using ReadyM.SDK.Services;

namespace ReadyM.SDK.Tests.Server.Services;

public class ServiceScheduleTests
{
    private sealed class Script(string mod, ServiceKey[] after) : IScriptService
    {
        public ServiceKey Key { get; } = new(null, mod, "Shared");
        public (int Priority, ServiceKey[] Before, ServiceKey[] After) Order => (100, [], after);
        public ServiceSwitch Switch { get; } = new();
        public int Starts { get; private set; }
        public int Stops { get; private set; }
        public void Start() => Starts++;
        public void Update(in UpdateTime time) { }
        public void Switched(bool enabled) { }
        public void Stop() => Stops++;
    }

    [Fact]
    public void A_late_cycle_cannot_poison_the_next_tick_or_remove_another_mods_service()
    {
        using var scope = new ServiceContainer(new Journal());
        ServerSdk.Register(scope.Services);
        var schedule = scope.Services.Resolve<ServiceSchedule>();
        var first = new Script("one", []);
        schedule.Add(first);
        schedule.SealStartup();
        schedule.StartScripts();
        var second = new Script("two", [first.Key]);
        schedule.Add(second);
        Assert.Equal(0, second.Starts);
        Assert.Equal([first, second], schedule.BeginTick());
        var bad = new Script("three", [new ServiceKey(null, "three", "Shared")]);
        Assert.Throws<ServiceOrderException>(() => schedule.Add(bad));
        Assert.Null(schedule.Find(bad.Key));
        schedule.Remove(new Script("two", []));
        Assert.Equal([first, second], schedule.BeginTick());
        Assert.Equal((1, 1, 0), (first.Starts, second.Starts, bad.Starts));
        schedule.Remove(second);
        schedule.StopScripts();
        Assert.Equal((1, 1), (first.Stops, second.Stops));
    }
}
