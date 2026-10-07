using Darkraise.Imaging.Scheduling;
using Xunit;

namespace Darkraise.Imaging.Tests.Scheduling;

// xUnit1051 wants TestContext.Current.CancellationToken threaded into every call whose signature
// merely accepts a CancellationToken. Here that token would flow into WorkerPool.Enqueue's per-job
// cancellation handle (the scheduler contract under test) and into SemaphoreSlim.Wait() running on
// a raw worker thread outside the test's AsyncLocal context — conflating test-run cancellation with
// job cancellation would change what these tests exercise, so the rule is suppressed for this file.
#pragma warning disable xUnit1051

public sealed class WorkerPoolTests
{
    [Fact]
    public async Task InteractiveJob_PreemptsSlicedBackgroundJob()
    {
        using var pool = new WorkerPool(threadCount: 1, ImagingProcess.DefaultApplicationName); // single worker forces interleaving
        var order = new List<string>();
        var gate = new SemaphoreSlim(0);
        using var interactiveEnqueued = new ManualResetEventSlim(false);
        var backgroundDone = new TaskCompletionSource();
        var interactiveDone = new TaskCompletionSource();
        int slices = 0;
        int finishAt = -1;

        // The background job must still be unfinished when the interactive job is enqueued, or there is no
        // preemption to observe and the ordering assertion below measures scheduling luck instead of the
        // scheduler. Five 1 ms slices took ~5 ms total, so any hiccup between the gate release and the
        // Enqueue below let the whole job finish first — the measured failure was "interactive" landing
        // last in `order`. It now keeps yielding until the interactive job is actually queued.
        const int SliceCap = 10_000; // a broken scheduler fails the ordering assertion instead of hanging
        pool.Enqueue(
            EngineJob.Sliced(
                JobLane.Background,
                ctx =>
                {
                    if (slices++ == 0)
                        gate.Release(); // signal: first slice ran
                    lock (order)
                        order.Add($"bg{slices}");
                    Thread.Sleep(1); // simulate non-zero tile work
                    if (!interactiveEnqueued.IsSet && slices < SliceCap)
                        return false; // nothing to preempt yet: yield and come back
                    if (finishAt < 0)
                        finishAt = slices + 2; // leave slices AFTER the enqueue for interactive to cut in
                    if (slices >= finishAt)
                    {
                        backgroundDone.TrySetResult();
                        return true;
                    }
                    return false;
                }
            )
        );
        Assert.True(await gate.WaitAsync(HangGuard.Timeout), "the background job never ran its first slice");

        // A background action is queued FIRST, then the interactive one. This is what makes the assertion
        // diagnostic: with a single worker, "ran at the sliced job's next yield" is satisfied by plain FIFO
        // within one lane, so ordering against the SLICED job alone proves nothing about lane priority — a
        // neuter that demoted this job to Background still passed. Ordering against an earlier-queued
        // background action cannot: FIFO puts bg-late first, lane priority puts interactive first.
        var backgroundLateDone = new TaskCompletionSource();
        pool.Enqueue(
            EngineJob.FromAction(
                JobLane.Background,
                _ =>
                {
                    lock (order)
                        order.Add("bg-late");
                    backgroundLateDone.SetResult();
                }
            )
        );
        pool.Enqueue(
            EngineJob.FromAction(
                JobLane.Interactive,
                _ =>
                {
                    lock (order)
                        order.Add("interactive");
                    interactiveDone.SetResult();
                }
            )
        );
        interactiveEnqueued.Set(); // only now may the sliced background job finish
        await interactiveDone.Task.WaitAsync(HangGuard.Timeout);
        await backgroundLateDone.Task.WaitAsync(HangGuard.Timeout);
        await backgroundDone.Task.WaitAsync(HangGuard.Timeout);

        int interactiveAt,
            bgLateAt,
            total;
        string observed;
        lock (order)
        {
            interactiveAt = order.IndexOf("interactive");
            bgLateAt = order.IndexOf("bg-late");
            total = order.Count;
            observed = string.Join(",", order);
        }
        Assert.True(
            interactiveAt >= 0 && bgLateAt >= 0 && interactiveAt < bgLateAt,
            $"the interactive lane did not take priority: interactive at {interactiveAt}, "
                + $"bg-late (queued FIRST) at {bgLateAt}. order=[{observed}]"
        );
        Assert.True(
            interactiveAt < total - 1,
            $"the interactive job did not preempt the sliced job: no slice followed it. order=[{observed}]"
        );
    }

    [Fact]
    public async Task CancelledJob_IsSkippedWithoutRunning()
    {
        using var pool = new WorkerPool(threadCount: 1, ImagingProcess.DefaultApplicationName);
        using var cts = new CancellationTokenSource();
        var blocker = new SemaphoreSlim(0);
        var ran = false;
        pool.Enqueue(EngineJob.FromAction(JobLane.Background, _ => blocker.Wait()));
        pool.Enqueue(EngineJob.FromAction(JobLane.Background, _ => ran = true), cts.Token);
        cts.Cancel();
        blocker.Release();
        await Task.Delay(200);
        Assert.False(ran);
    }

    [Fact]
    public void HasQueuedWork_ReflectsLaneState()
    {
        using var pool = new WorkerPool(threadCount: 1, ImagingProcess.DefaultApplicationName);
        var blocker = new SemaphoreSlim(0);
        var started = new SemaphoreSlim(0);
        pool.Enqueue(
            EngineJob.FromAction(
                JobLane.Background,
                _ =>
                {
                    started.Release();
                    blocker.Wait();
                }
            )
        );
        Assert.True(started.Wait(HangGuard.Timeout), "the background job never started"); // ensure the worker is inside the background
        // job before enqueueing interactive, so the always-drain-interactive-first scan can't consume
        // and finish it ahead of the assertion below
        pool.Enqueue(EngineJob.FromAction(JobLane.Interactive, _ => { }));
        Assert.True(pool.HasQueuedWork(JobLane.Interactive));
        blocker.Release();
    }
}

#pragma warning restore xUnit1051
