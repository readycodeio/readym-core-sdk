using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Microsoft.Extensions.Logging;
using ReadyM.Api.ECS.Registry;
using ReadyM.Api.ECS.Systems;
using ReadyM.Api.Helpers;
using ReadyM.Api.Mapping;
using ReadyM.Api.Mapping.Events;
using ReadyM.Api.Mapping.Policies.Event.Common;
using ReadyM.Api.Mapping.Tags;
using ReadyM.Api.Tests.Async;
using ReadyM.Api.Tests.TestEvents;

namespace ReadyM.Api.Tests;

/// <summary>What is queued for the ECS thread runs in the scheduler's own group, never in the query loop of another one.</summary>
public class SchedulerSystemGroupTests
{
    private readonly FailOnErrorLogger _log = new();
    private readonly EntityStore _world = new();
    private readonly List<string> _ran = [];
    private readonly SystemRoot _root;
    private readonly TestSchedulerSystem _receive;
    private readonly LoopSystem _loop = new();

    public SchedulerSystemGroupTests()
    {
        _root = new SystemRoot(_world);
        _receive = new TestSchedulerSystem(_log);
        var receiveGroup = new SchedulerSystemGroup("Receive", _receive);
        var syncGroup = new SystemGroup("Sync");
        _root.Add(receiveGroup);
        _root.Add(syncGroup);
        receiveGroup.Add(_receive);
        syncGroup.Add(_loop);
    }

    [Fact]
    public void A_delete_queued_before_an_event_raised_in_a_query_loop_runs_once_after_the_loop_and_before_the_event()
    {
        var sideChannel = new DataSideChannel(new NativeComponentRegistry([]));
        var events = new MappedEventManager(sideChannel,
            new MappingPolicyDirectory(sideChannel, [], [new AlwaysPropagatesEventPolicyFactory(sideChannel)]), _receive.Scheduler, _log);
        events.RegisterEcsEventHandler<ManagedEventData>(_ => _ran.Add("event"));

        var entity = _world.CreateEntity(new Position());
        _loop.InLoop = () =>
        {
            // The network thread hands over a delete once the receive group of this frame is done
            var network = new Thread(() => _receive.Scheduler.Schedule((_, entity0) =>
            {
                entity0.DeleteEntity();
                _ran.Add("delete");
            }, entity));
            network.Start();
            network.Join();

            events.NotifyEcsIfApplicable(new ManagedEventData { IntValue = 5 }, default(EmptyContext));
            _ran.Add("loop");
        };

        _root.Update(default);

        Assert.Equal(["loop"], _ran);
        Assert.False(entity.IsNull);

        _loop.InLoop = null;
        _root.Update(default);
        _root.Update(default);

        Assert.Equal(["loop", "delete", "event"], _ran);
        Assert.True(entity.IsNull);
    }

    private sealed class TestSchedulerSystem(ILogger logger) : SchedulerSystemBase(logger);

    private sealed class LoopSystem : QuerySystem<Position>
    {
        public Action? InLoop { get; set; }

        protected override void OnUpdate() => Query.ForEachEntity((ref Position _, Entity _) => InLoop?.Invoke());
    }
}
