using Microsoft.Extensions.Logging;
using ReadyM.Api.Helpers;
using ReadyM.Api.Tests.Async;

namespace ReadyM.Api.Tests;

/// <summary>
/// Work runs only on the thread the scheduler was given. Before there is one it waits, or is refused when the caller
/// needs the answer now; once the thread is gone it is dropped with a warning, and nobody is left waiting.
/// </summary>
public class PendingActionUpdaterThreadTests
{
    // Far below the default timeout of a synchronous call, which nobody may have to sit out
    private const int Soon = 10_000;

    private readonly List<string> _ran = [];
    private readonly CapturingLogger _log = new();
    private readonly PendingActionUpdater<List<string>> _updater;

    public PendingActionUpdaterThreadTests() => _updater = new PendingActionUpdater<List<string>>(_ran, _log);

    // Every overload, each running "call"
    public static readonly TheoryData<string> Scheduling = new(Schedules.Keys);
    public static readonly TheoryData<string> Awaited = new(Awaits.Keys);
    public static readonly TheoryData<string> Synchronous = new(Synchronously.Keys);

    private static Dictionary<string, Action<PendingActionScheduler<List<string>>>> Schedules => new()
    {
        ["Schedule0"] = s => s.Schedule(static r => r.Add("call")),
        ["Schedule1"] = s => s.Schedule(static (r, _) => r.Add("call"), 1),
        ["Schedule2"] = s => s.Schedule(static (r, _, _) => r.Add("call"), 1, 2),
        ["Schedule3"] = s => s.Schedule(static (r, _, _, _) => r.Add("call"), 1, 2, 3),
        ["Schedule4"] = s => s.Schedule(static (r, _, _, _, _) => r.Add("call"), 1, 2, 3, 4),
        ["Schedule5"] = s => s.Schedule(static (r, _, _, _, _, _) => r.Add("call"), 1, 2, 3, 4, 5),
        ["ScheduleFunc0"] = s => s.ScheduleFunc(static r => Call(r)),
        ["ScheduleFunc1"] = s => s.ScheduleFunc(static (r, _) => Call(r), 1),
        ["ScheduleFunc2"] = s => s.ScheduleFunc(static (r, _, _) => Call(r), 1, 2),
        ["ScheduleFunc3"] = s => s.ScheduleFunc(static (r, _, _, _) => Call(r), 1, 2, 3),
    };

    private static Dictionary<string, Func<PendingActionScheduler<List<string>>, Task>> Awaits => new()
    {
        ["RunAsync0"] = s => s.RunAsync(static r => r.Add("call")).AsTask(),
        ["RunAsync1"] = s => s.RunAsync(static (r, _) => r.Add("call"), 1).AsTask(),
        ["RunAsync2"] = s => s.RunAsync(static (r, _, _) => r.Add("call"), 1, 2).AsTask(),
        ["RunAsync3"] = s => s.RunAsync(static (r, _, _, _) => r.Add("call"), 1, 2, 3).AsTask(),
        ["RunAsync4"] = s => s.RunAsync(static (r, _, _, _, _) => r.Add("call"), 1, 2, 3, 4).AsTask(),
        ["RunAsync5"] = s => s.RunAsync(static (r, _, _, _, _, _) => r.Add("call"), 1, 2, 3, 4, 5).AsTask(),
        ["RunFuncAsync0"] = s => s.RunFuncAsync(static r => Call(r)).AsTask(),
        ["RunFuncAsync1"] = s => s.RunFuncAsync(static (r, _) => Call(r), 1).AsTask(),
        ["RunFuncAsync2"] = s => s.RunFuncAsync(static (r, _, _) => Call(r), 1, 2).AsTask(),
        ["RunFuncAsync3"] = s => s.RunFuncAsync(static (r, _, _, _) => Call(r), 1, 2, 3).AsTask(),
    };

    private static Dictionary<string, Action<PendingActionScheduler<List<string>>>> Synchronously => new()
    {
        ["Action0"] = s => s.RunSynchronously(static r => r.Add("call")),
        ["Action1"] = s => s.RunSynchronously(static (r, _) => r.Add("call"), 1),
        ["Action2"] = s => s.RunSynchronously(static (r, _, _) => r.Add("call"), 1, 2),
        ["Action3"] = s => s.RunSynchronously(static (r, _, _, _) => r.Add("call"), 1, 2, 3),
        ["Action4"] = s => s.RunSynchronously(static (r, _, _, _, _) => r.Add("call"), 1, 2, 3, 4),
        ["Action5"] = s => s.RunSynchronously(static (r, _, _, _, _, _) => r.Add("call"), 1, 2, 3, 4, 5),
        ["Func0"] = s => s.RunSynchronously(static r => Call(r)),
        ["Func1"] = s => s.RunSynchronously(static (r, _) => Call(r), 1),
        ["Func2"] = s => s.RunSynchronously(static (r, _, _) => Call(r), 1, 2),
        ["Func3"] = s => s.RunSynchronously(static (r, _, _, _) => Call(r), 1, 2, 3),
    };

    private static int Call(List<string> ran)
    {
        ran.Add("call");
        return ran.Count;
    }

    // -- before the first thread -------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Scheduling))]
    public void Scheduled_work_waits_for_the_first_thread(string overload)
    {
        Schedules[overload](_updater);
        Assert.Empty(_ran);

        _updater.SetThread(Thread.CurrentThread);
        Assert.Empty(_ran);
        Assert.True(_updater.Update());

        Assert.Equal(["call"], _ran);
        Assert.Empty(Warnings());
    }

    [Theory]
    [MemberData(nameof(Awaited))]
    public async Task Awaited_work_waits_for_the_first_thread(string overload)
    {
        var call = Awaits[overload](_updater);
        Assert.False(call.IsCompleted);

        _updater.SetThread(Thread.CurrentThread);
        _updater.Update();

        await call;
        Assert.Equal(["call"], _ran);
    }

    [Theory]
    [MemberData(nameof(Synchronous))]
    public void A_synchronous_call_is_refused_before_the_first_thread(string overload)
    {
        AssertRefusedSoon(() => Synchronously[overload](_updater), "no thread yet");

        _updater.SetThread(Thread.CurrentThread);
        Assert.False(_updater.Update());
        Assert.Empty(_ran);
    }

    [Fact]
    public void What_waited_for_the_first_thread_runs_in_order()
    {
        _updater.Schedule(static r => r.Add("1"));
        _updater.Schedule(static (r, name) => r.Add(name), "2");
        _ = _updater.RunAsync(static r => r.Add("3")).AsTask();
        _updater.Schedule(static (r, name) => r.Add(name), "4");

        _updater.SetThread(Thread.CurrentThread);
        _updater.Schedule(static r => r.Add("5"));

        Assert.Equal(["1", "2", "3", "4", "5"], _ran);
    }

    [Fact]
    public void Without_a_thread_every_thread_is_the_wrong_one()
    {
        AssertAllRefused("no thread yet");

        _updater.SetThread(Thread.CurrentThread);
        _updater.EnsureThread();
        _updater.SetThread(null);

        AssertAllRefused("has ended");

        void AssertAllRefused(string reason)
        {
            foreach (var call in new Action[] { _updater.EnsureThread, () => _updater.Update(), _updater.BeginHold, _updater.EndHold })
                Assert.Contains(reason, Assert.Throws<InvalidOperationException>(call).Message);
        }
    }

    // -- after the thread ended --------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Scheduling))]
    public void Work_scheduled_after_the_thread_ended_is_dropped_with_one_warning(string overload)
    {
        End();

        Schedules[overload](_updater);

        Assert.Single(Warnings());
        AssertNothingLeft();
    }

    [Theory]
    [MemberData(nameof(Awaited))]
    public async Task Awaited_work_fails_at_once_after_the_thread_ended(string overload)
    {
        End();

        var call = Awaits[overload](_updater);

        Assert.True(call.IsCompleted);
        Assert.Contains("has ended", (await Assert.ThrowsAsync<InvalidOperationException>(() => call)).Message);
        AssertNothingLeft();
    }

    [Theory]
    [MemberData(nameof(Synchronous))]
    public void A_synchronous_call_is_refused_after_the_thread_ended(string overload)
    {
        End();

        AssertRefusedSoon(() => Synchronously[overload](_updater), "has ended");
        AssertNothingLeft();
    }

    // -- queued as the thread ends -----------------------------------------------------------------------

    [Fact]
    public void What_is_still_queued_when_the_thread_ends_is_dropped_with_one_warning_and_every_waiter_is_told()
    {
        SynchronizationContext.SetSynchronizationContext(null); // Else the test's context, and not SetThread, completes the calls
        foreach (var schedule in Schedules.Values)
            schedule(_updater);
        var awaited = Awaits.Values.Select(call => call(_updater)).ToList();
        _updater.SetThread(Thread.CurrentThread);

        _updater.SetThread(null);

        Assert.All(awaited, call => Assert.IsType<InvalidOperationException>(call.Exception?.InnerException));
        Assert.Contains($" {Schedules.Count + Awaits.Count} ", Assert.Single(Warnings()));
        AssertNothingLeft();
    }

    [Theory]
    [MemberData(nameof(Synchronous))]
    public void A_synchronous_call_that_waits_as_the_thread_ends_is_told_at_once(string overload)
    {
        _updater.SetThread(Thread.CurrentThread);
        var call = Task.Factory.StartNew(() => Synchronously[overload](_updater), TaskCreationOptions.LongRunning);
        // The caller blocks once its work is queued, and only this thread could run it
        Assert.True(SpinWait.SpinUntil(() => call.Status == TaskStatus.Running && Queued() == 1, Soon));

        _updater.SetThread(null);

        Assert.True(((IAsyncResult)call).AsyncWaitHandle.WaitOne(Soon), "The caller was left waiting");
        Assert.IsType<InvalidOperationException>(call.Exception?.InnerException);
        Assert.Empty(_ran);
    }

    /// <summary>What a waiter does next may need the scheduler from yet another thread, so it is not told under the lock.</summary>
    [Fact]
    public void A_waiter_is_told_outside_the_lock()
    {
        SynchronizationContext.SetSynchronizationContext(null); // Else the test's context, and not SetThread, runs the rest of Wait
        var other = false;
        var waiter = Wait();
        _updater.SetThread(Thread.CurrentThread);

        _updater.SetThread(null);

        Assert.True(waiter.IsCompletedSuccessfully);
        Assert.True(other, "Another thread could not use the scheduler meanwhile");

        async Task Wait()
        {
            try
            {
                await _updater.RunAsync(static r => r.Add("call"));
            }
            catch (InvalidOperationException)
            {
                var thread = new Thread(() => _updater.Schedule(static r => r.Add("late"))) { IsBackground = true };
                thread.Start();
                other = thread.Join(Soon);
            }
        }
    }

    [Fact]
    public void An_action_that_ends_the_thread_is_the_last_to_run()
    {
        _updater.Schedule(static r => r.Add("1"));
        _updater.Schedule(static (_, self) => self.SetThread(null), _updater);
        _updater.Schedule(static r => r.Add("3"));
        _updater.SetThread(Thread.CurrentThread);

        _updater.Update();

        Assert.Equal(["1"], _ran);
        Assert.Contains(" 1 ", Assert.Single(Warnings()));
    }

    [Fact]
    public void A_new_thread_runs_what_is_scheduled_from_then_on()
    {
        End();
        _updater.Schedule(static r => r.Add("late"));

        _updater.SetThread(Thread.CurrentThread);
        _updater.Schedule(static r => r.Add("new"));

        Assert.Equal(["new"], _ran);
    }

    /// <summary>Threads schedule the whole time while the thread ends: each call is run, or dropped, or refused, none is lost.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void A_new_thread_runs_everything_also_after_queued_work_was_dropped(int dropped)
    {
        _updater.SetThread(new Thread(() => { }));
        for (var i = 0; i < dropped; i++)
            _updater.Schedule(static r => r.Add("dropped"));
        _updater.SetThread(null);

        _updater.SetThread(new Thread(() => { }));
        _updater.Schedule(static r => r.Add("first"));
        _updater.Schedule(static (r, what) => r.Add(what), "second");
        _updater.SetThread(Thread.CurrentThread);

        Assert.True(_updater.Update());
        Assert.Equal(["first", "second"], _ran);
    }

    /// <summary>As when the server could not start: whoever waits for the first thread has to hear that none comes.</summary>
    [Fact]
    public async Task A_thread_that_never_came_can_be_given_up()
    {
        var waiting = _updater.RunAsync(static r => r.Add("call")).AsTask();
        _updater.SetThread(null);

        Assert.Same(waiting, await Task.WhenAny(waiting, Task.Delay(Soon)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => waiting);
        Assert.Single(Warnings());
        AssertNothingLeft();
    }

    [Fact]
    public void No_call_slips_into_the_queue_as_the_thread_ends()
    {
        for (var round = 0; round < 50; round++)
        {
            var updater = new PendingActionUpdater<List<string>>([], new CapturingLogger());
            updater.SetThread(Thread.CurrentThread);
            using var ready = new CountdownEvent(3);
            var callers = Enumerable.Range(0, 3).Select(_ => Task.Factory.StartNew(() =>
            {
                ready.Signal();
                while (true)
                {
                    try
                    {
                        updater.RunSynchronously(static r => r.Add("call"), Soon);
                    }
                    catch (InvalidOperationException)
                    {
                        return;
                    }
                }
            }, TaskCreationOptions.LongRunning)).ToArray();

            Assert.True(ready.Wait(Soon));
            for (var i = 0; i < round; i++)
                updater.Update();
            updater.SetThread(null);

            Assert.True(Task.WaitAll(callers, Soon), "A caller was left waiting");
        }
    }

    // -- helpers -----------------------------------------------------------------------------------------

    private void End()
    {
        _updater.SetThread(Thread.CurrentThread);
        _updater.SetThread(null);
        Assert.Empty(Warnings());
    }

    private void AssertNothingLeft()
    {
        _updater.SetThread(Thread.CurrentThread);
        Assert.False(_updater.Update());
        Assert.Empty(_ran);
    }

    // The queue is not shown
    private int Queued()
        => (int)typeof(PendingActionScheduler<List<string>>)
            .GetField("_queueIndex", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(_updater)!;

    private static void AssertRefusedSoon(Action call, string reason)
    {
        var refusal = Task.Factory.StartNew(() => Record.Exception(call), TaskCreationOptions.LongRunning);
        Assert.True(refusal.Wait(Soon), "The caller was left waiting");
        Assert.Contains(reason, Assert.IsType<InvalidOperationException>(refusal.Result).Message);
    }

    private List<string> Warnings()
    {
        Assert.DoesNotContain(_log.Entries, entry => entry.Level > LogLevel.Warning);
        return _log.Entries.Where(entry => entry.Level == LogLevel.Warning).Select(entry => entry.Message).ToList();
    }
}
