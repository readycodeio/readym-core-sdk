using System;
using System.Runtime.CompilerServices;
using System.Threading;
using Microsoft.Extensions.Logging;

namespace ReadyM.Api.Helpers;

internal class PendingActionUpdater<TContext>(TContext context, ILogger logger) : PendingActionScheduler<TContext>(context, logger)
{
    public Thread? Thread
        => thread;

    /// <summary>The thread was cleared: what is scheduled from now on is dropped with a warning.</summary>
    public bool HasEnded
        => ended;

    private bool _insideUpdate;

    public override bool Update()
    {
        if (_insideUpdate || IsHeld)
            return false;

        EnsureThread();

        try
        {
            _insideUpdate = true;
            EnterLock();

            (_oldQueue, _queue) = (_queue, _oldQueue);
            var queueCount = _queueIndex;
            _queue.Clear();
            _queueIndex = 0;

            for (var i = 0; i < queueCount; i++)
            {
                if (_oldQueue[i] is not { } group)
                    break; // The action before it cleared the thread, which dropped the rest

                _oldQueue[i] = null;
                try
                {
                    group.Update();
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Error while updating pending action group {GroupName}", group);
                }
            }

            return queueCount > 0;
        }
        finally
        {
            ExitLock();
            _insideUpdate = false;
        }
    }

    /// <summary>
    /// Until the first thread is set, work is queued for it. Null says that the thread runs nothing any more: what is still
    /// queued is dropped with a warning, and whoever waits for some of it gets an exception.
    /// </summary>
    public void SetThread(Thread? newThread)
    {
        EnterLock();
        try
        {
            if (newThread == null && ended)
                return;

            thread = newThread;
            ended = newThread == null;

            if (ended)
                DropQueue();
        }
        finally
        {
            ExitLock();
        }
    }
}
