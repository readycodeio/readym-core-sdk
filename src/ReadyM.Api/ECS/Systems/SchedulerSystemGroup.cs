using System;
using Friflo.Engine.ECS.Systems;

namespace ReadyM.Api.ECS.Systems;

internal class SchedulerSystemGroup : SystemGroup, IDisposable
{
    private readonly SchedulerSystemBase schedulerSystem;
    private bool _insideDelay;

    public SchedulerSystemGroup(string name, SchedulerSystemBase schedulerSystem) : base(name)
    {
        this.schedulerSystem = schedulerSystem;
        SafeBeginDelay();
    }

    // TODO: Not supported at the moment
    public void Dispose()
    {
        SafeEndDelay();
    }

    // Not OnUpdateGroupBegin and OnUpdateGroupEnd: those of every sibling group run before the first and after the last of
    // them updates, so the scheduler would run queued actions inside the query loops of the groups after this one.
    protected override void OnUpdateGroup()
    {
        SafeEndDelay();
        try
        {
            base.OnUpdateGroup();
        }
        finally
        {
            SafeBeginDelay();
        }
    }
    
    private void SafeBeginDelay()
    {
        if (_insideDelay)
            return;
        
        schedulerSystem.BeginDelay();
        _insideDelay = true;
    }

    private void SafeEndDelay()
    {
        if (!_insideDelay)
            return;
        
        schedulerSystem.EndDelay();
        _insideDelay = false;
    }
}