using System.Collections.Concurrent;
using System.Diagnostics;
using Darkraise.Imaging.Editor.Canvas;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

public sealed class FrameAnalysisWorkerTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    [Fact]
    public void PostedWork_RunsInOrder_OnOneNamedBackgroundThread()
    {
        using var worker = new FrameAnalysisWorker();
        var ran = new ConcurrentQueue<(int Order, string? Thread, bool Background)>();
        using var done = new ManualResetEventSlim();

        for (int i = 0; i < 3; i++)
        {
            int order = i;
            worker.Post(() => ran.Enqueue((order, Thread.CurrentThread.Name, Thread.CurrentThread.IsBackground)));
        }
        worker.Post(done.Set);

        Assert.True(done.Wait(Timeout, TestContext.Current.CancellationToken));
        Assert.Equal(new[] { 0, 1, 2 }, ran.Select(r => r.Order));
        Assert.All(ran, r => Assert.Equal(FrameAnalysisWorker.ThreadName, r.Thread));
        Assert.All(ran, r => Assert.True(r.Background));
    }

    [Fact]
    public void Dispose_FinishesTheQueuedWork_AndStopsTheThread()
    {
        var worker = new FrameAnalysisWorker();
        int ran = 0;
        worker.Post(() => Thread.Sleep(50));
        worker.Post(() => Interlocked.Increment(ref ran));

        worker.Dispose();

        Assert.Equal(1, Volatile.Read(ref ran));
        Assert.False(worker.IsRunningForTest);
    }

    [Fact]
    public void Dispose_Twice_DoesNotThrow()
    {
        var worker = new FrameAnalysisWorker();

        worker.Dispose();
        var second = Record.Exception(worker.Dispose);

        Assert.Null(second);
        Assert.False(worker.IsRunningForTest);
    }

    [Fact]
    public void ARunThatDisposesItsOwnWorker_ReturnsWithoutWaitingForItself()
    {
        var worker = new FrameAnalysisWorker();
        var elapsed = TimeSpan.MaxValue;
        using var done = new ManualResetEventSlim();
        worker.Post(() =>
        {
            var clock = Stopwatch.StartNew();
            worker.Dispose();
            elapsed = clock.Elapsed;
            done.Set();
        });

        Assert.True(done.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Assert.True(
            elapsed < TimeSpan.FromSeconds(1),
            $"Dispose from the worker's own run took {elapsed.TotalMilliseconds:F0} ms"
        );
    }
}
