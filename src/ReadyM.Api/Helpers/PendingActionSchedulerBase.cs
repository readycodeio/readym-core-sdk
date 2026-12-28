using System;
using System.Collections.Generic;
using System.Threading;
using LiteNetLib.Utils;

namespace ReadyM.Api.Helpers;

internal abstract class PendingActionSchedulerBase
{
    protected const int MaxGroupCount = 256;
    protected const int MaxPendingItemCount = 2048;
    protected const int MaxPendingGroupItemCount = 512;

    protected Thread? thread;

    public void EnsureThread()
    {
        if (thread != null && thread != Thread.CurrentThread)
            throw new InvalidOperationException($"This call should be made from the thread that created the scheduler. Expected: {thread}, Actual: {Thread.CurrentThread}");
    }

    public NetDataWriter MakeSafe(NetDataWriter writer)
    {
        if (thread == null || thread == Thread.CurrentThread)
            return writer;

        var writerCopy = new NetDataWriter(true, writer.Length);
        writerCopy.Put(writer.Data);
        return writerCopy;
    }

    public List<T> MakeSafe<T>(List<T> lst)
    {
        if (thread == null || thread == Thread.CurrentThread)
            return lst;

        return new List<T>(lst);
    }

    public ReadOnlyList<T> MakeSafe<T>(ReadOnlyList<T> lst)
    {
        if (thread == null || thread == Thread.CurrentThread)
            return lst;

        return new([..lst]);
    }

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