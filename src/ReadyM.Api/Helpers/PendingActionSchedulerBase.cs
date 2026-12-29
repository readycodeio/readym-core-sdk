using System;
using System.Threading;

namespace ReadyM.Api.Helpers;

internal abstract class PendingActionSchedulerBase
{
    protected const int MaxGroupCount = 256;
    protected const int MaxPendingItemCount = 2048;
    protected const int MaxPendingGroupItemCount = 512;

    protected Thread? thread;

    // A thread was set and then cleared, so nothing runs what is scheduled from now on
    protected bool ended;

    public void EnsureThread()
    {
        if (thread == null)
            throw MakeNoThreadException();

        if (thread != Thread.CurrentThread)
            throw new InvalidOperationException($"This call should be made from the thread that created the scheduler. Expected: {thread}, Actual: {Thread.CurrentThread}");
    }

    protected InvalidOperationException MakeNoThreadException()
        => new(ended ? "The scheduler's thread has ended." : "The scheduler has no thread yet.");

    public abstract bool Update();

    private int _held;

    /// <summary>Keeps what other threads queued from running until <see cref="EndHold"/>.</summary>
    public void BeginHold()
    {
        EnsureThread();
        _held++;
    }

    public void EndHold()
    {
        EnsureThread();

        if (_held <= 0)
            throw new InvalidOperationException("No hold in progress");

        _held--;
    }

    protected bool IsHeld
        => _held > 0;
}