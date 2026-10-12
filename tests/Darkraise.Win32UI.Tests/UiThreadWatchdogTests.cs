namespace Darkraise.Win32UI.Tests;

using System.Collections.Concurrent;
using Darkraise.Win32UI.Core;

/// <summary>
/// <see cref="UiThreadWatchdog"/> reports a dispatch that never returns, names the activity in scope, and
/// stays quiet for dispatches that finish promptly or run inside a <see cref="UiThreadWatchdog.Pause"/>.
/// The pump is simulated by driving BeginDispatch/EndDispatch directly — the tests are about the detector,
/// not about Win32.
/// </summary>
[Collection("MessageLoop")]
public class UiThreadWatchdogTests : IDisposable
{
    private static readonly TimeSpan Threshold = TimeSpan.FromMilliseconds(120);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(15);

    private readonly ConcurrentQueue<UiThreadStall> _stalls = new();

    public void Dispose()
    {
        UiThreadWatchdog.Stop();
        GC.SuppressFinalize(this);
    }

    private void StartWatching() => UiThreadWatchdog.Start(Threshold, _stalls.Enqueue, Poll);

    /// <summary>
    /// For the tests that assert NOTHING is reported. They run alongside the rest of a 10k-test suite, so a
    /// thread can lose the CPU for a long time between BeginDispatch and EndDispatch; a threshold in the
    /// hundreds of milliseconds would make those tests fail on scheduler noise rather than on a real defect.
    /// Nothing in these tests blocks for anywhere near this long deliberately.
    /// </summary>
    private void StartWatchingWithGenerousThreshold() => UiThreadWatchdog.Start(TimeSpan.FromSeconds(30), _stalls.Enqueue, Poll);

    private bool WaitForStall(Func<UiThreadStall, bool> predicate, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(30));
        while (DateTime.UtcNow < deadline)
        {
            if (_stalls.Any(predicate))
                return true;
            Thread.Sleep(10);
        }
        return false;
    }

    [Fact]
    public void BlockedDispatch_IsReported()
    {
        StartWatching();

        UiThreadWatchdog.BeginDispatch(0x0113); // WM_TIMER
        try
        {
            Assert.True(WaitForStall(s => !s.Recovered), "the watchdog never reported the blocked dispatch");
        }
        finally
        {
            UiThreadWatchdog.EndDispatch();
        }

        var stall = _stalls.First(s => !s.Recovered);
        Assert.Equal(0x0113u, stall.Message);
        Assert.True(
            stall.Duration >= Threshold,
            $"reported duration {stall.Duration.TotalMilliseconds}ms is below the threshold"
        );
    }

    [Fact]
    public void ActivityLabel_IsCarriedByTheReport()
    {
        StartWatching();

        using (UiThreadWatchdog.Activity("OpenProject"))
        {
            UiThreadWatchdog.BeginDispatch(0x0111); // WM_COMMAND
            try
            {
                Assert.True(WaitForStall(s => s.Activity == "OpenProject"), "no report carried the activity label");
            }
            finally
            {
                UiThreadWatchdog.EndDispatch();
            }
        }
    }

    [Fact]
    public void ActivityScope_RestoresTheEnclosingLabel()
    {
        StartWatching();

        using (UiThreadWatchdog.Activity("outer"))
        {
            using (UiThreadWatchdog.Activity("inner"))
                Assert.Equal("inner", UiThreadWatchdog.CurrentActivityForTest);

            Assert.Equal("outer", UiThreadWatchdog.CurrentActivityForTest);
        }

        Assert.Null(UiThreadWatchdog.CurrentActivityForTest);
    }

    [Fact]
    public void RecoveryReport_CarriesTheStallMagnitude()
    {
        StartWatching();

        UiThreadWatchdog.BeginDispatch(0x000F); // WM_PAINT
        Assert.True(WaitForStall(s => !s.Recovered), "the watchdog never reported the blocked dispatch");
        Thread.Sleep(Threshold); // keep blocking, so the recovery report is measurably longer than the trip
        UiThreadWatchdog.EndDispatch();

        Assert.True(WaitForStall(s => s.Recovered), "the watchdog never reported the recovery");

        var tripped = _stalls.First(s => !s.Recovered);
        var recovered = _stalls.First(s => s.Recovered);
        Assert.True(
            recovered.Duration > tripped.Duration,
            $"recovery duration {recovered.Duration.TotalMilliseconds}ms should exceed the trip's {tripped.Duration.TotalMilliseconds}ms"
        );
    }

    [Fact]
    public void LongActivityOutsideAnyDispatch_IsReported()
    {
        // Startup runs before MessageLoop.Run dispatches anything, so a freeze there is invisible to the
        // dispatch timer. An outermost activity scope is timed on its own to cover exactly that phase.
        StartWatching();

        using (UiThreadWatchdog.Activity("Startup"))
            Assert.True(WaitForStall(s => s.Activity == "Startup" && !s.Recovered), "a long pre-pump activity was not reported");
    }

    [Fact]
    public void ShortActivityOutsideAnyDispatch_IsNotReported()
    {
        StartWatchingWithGenerousThreshold();

        for (int i = 0; i < 20; i++)
        {
            using (UiThreadWatchdog.Activity("quick"))
                Thread.Sleep(1);
        }

        Assert.Empty(_stalls);
    }

    [Fact]
    public void PromptDispatches_AreNotReported()
    {
        StartWatchingWithGenerousThreshold();

        for (int i = 0; i < 40; i++)
        {
            UiThreadWatchdog.BeginDispatch(0x0200); // WM_MOUSEMOVE
            UiThreadWatchdog.EndDispatch();
            Thread.Sleep(5);
        }

        Assert.Empty(_stalls);
    }

    [Fact]
    public void PausedRegion_IsNotReported()
    {
        StartWatching();
        UiThreadWatchdog.Pause();

        UiThreadWatchdog.BeginDispatch(0x0112); // WM_SYSCOMMAND — the modal move/size loop lives here
        Thread.Sleep((int)(Threshold.TotalMilliseconds * 3));
        UiThreadWatchdog.EndDispatch();
        UiThreadWatchdog.Resume();

        Assert.Empty(_stalls);
    }

    [Fact]
    public void StoppedWatchdog_ReportsNothing()
    {
        // Also the shipping default: the hooks MessageLoop calls on every message must be inert until Start.
        UiThreadWatchdog.BeginDispatch(0x000F);
        Thread.Sleep((int)(Threshold.TotalMilliseconds * 2));
        UiThreadWatchdog.EndDispatch();

        Assert.False(UiThreadWatchdog.IsRunning);
        Assert.Empty(_stalls);
    }

    [Fact]
    public void OneBlockedDispatch_IsReportedOnce_NotEveryPoll()
    {
        StartWatching();

        UiThreadWatchdog.BeginDispatch(0x000F);
        try
        {
            Assert.True(WaitForStall(s => !s.Recovered), "the watchdog never reported the blocked dispatch");
            Thread.Sleep((int)(Threshold.TotalMilliseconds * 3)); // many further polls elapse
            Assert.Single(_stalls);
        }
        finally
        {
            UiThreadWatchdog.EndDispatch();
        }
    }
}
