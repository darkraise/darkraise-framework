using System.Diagnostics;
using Darkraise.Win32UI.Automation;
using Darkraise.Win32UI.Tests.Automation.Support;

namespace Darkraise.Win32UI.Tests.Automation;

public class AutomationWaitTests
{
    [Fact]
    public void WaitFor_ReturnsTrueAsSoonAsConditionHolds()
    {
        Assert.True(AutomationWait.WaitFor(5, () => true));
    }

    [Fact]
    public void WaitFor_ReturnsFalseAfterTimeout()
    {
        var watch = Stopwatch.StartNew();
        Assert.False(AutomationWait.WaitFor(0.3, () => false));
        Assert.InRange(watch.ElapsedMilliseconds, 250, 5000);
    }

    [Fact]
    public void WaitFor_PreCancelledToken_ThrowsWithoutEvaluating()
    {
        var calls = 0;
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() =>
            AutomationWait.WaitFor(
                30,
                () =>
                {
                    calls++;
                    return false;
                },
                cts.Token
            )
        );
        Assert.Equal(0, calls);
    }

    [Fact]
    public void WaitFor_CancelledMidWait_ThrowsPromptly()
    {
        using var cancel = new TimedCancellation(200);
        var watch = Stopwatch.StartNew();
        Assert.ThrowsAny<OperationCanceledException>(() => AutomationWait.WaitFor(30, () => false, cancel.Token));
        Assert.True(watch.ElapsedMilliseconds < 5000, $"took {watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void WaitForReference_CancelledMidWait_Throws()
    {
        using var cancel = new TimedCancellation(200);
        Assert.ThrowsAny<OperationCanceledException>(() => AutomationWait.WaitFor<string>(30, () => null, cancel.Token));
    }

    [Fact]
    public void WaitForValue_CancelledMidWait_Throws()
    {
        using var cancel = new TimedCancellation(200);
        Assert.ThrowsAny<OperationCanceledException>(() => AutomationWait.WaitForValue<int>(30, () => null, cancel.Token));
    }

    [Fact]
    public void WaitForOrThrow_TimesOutWithTimeoutException()
    {
        Assert.Throws<TimeoutException>(() => AutomationWait.WaitForOrThrow(0.2, () => false));
    }

    [Fact]
    public void WaitForOrThrow_CancelledMidWait_Throws()
    {
        using var cancel = new TimedCancellation(200);
        Assert.ThrowsAny<OperationCanceledException>(() =>
            AutomationWait.WaitForOrThrow(30, () => false, cancellationToken: cancel.Token)
        );
    }

    [Fact]
    public void WaitFor_HugeTimeout_StillPolls()
    {
        var calls = 0;
        Assert.True(AutomationWait.WaitFor(double.MaxValue / 1000.0, () => ++calls >= 3));
        Assert.Equal(3, calls);
    }

    [Fact]
    public void Deadline_SaturatesInsteadOfOverflowing()
    {
        Assert.Equal(long.MaxValue, AutomationWait.Deadline(double.MaxValue / 1000.0));
    }

    [Fact]
    public void Ms_CancelledMidSleep_Throws()
    {
        using var cancel = new TimedCancellation(100);
        var watch = Stopwatch.StartNew();
        Assert.ThrowsAny<OperationCanceledException>(() => AutomationWait.Ms(30_000, cancel.Token));
        Assert.True(watch.ElapsedMilliseconds < 5000, $"took {watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void Seconds_CancelledMidSleep_Throws()
    {
        using var cancel = new TimedCancellation(100);
        var watch = Stopwatch.StartNew();
        Assert.ThrowsAny<OperationCanceledException>(() => AutomationWait.Seconds(30, cancel.Token));
        Assert.True(watch.ElapsedMilliseconds < 5000, $"took {watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void Ms_Infinite_SleepsUntilCancelled()
    {
        using var cancel = new TimedCancellation(300);
        var watch = Stopwatch.StartNew();
        Assert.ThrowsAny<OperationCanceledException>(() => AutomationWait.Ms(Timeout.Infinite, cancel.Token));
        Assert.InRange(watch.ElapsedMilliseconds, 200, 5000);
    }

    [Fact]
    public void Ms_Zero_ReturnsImmediately()
    {
        using var cts = new CancellationTokenSource();
        var watch = Stopwatch.StartNew();
        AutomationWait.Ms(0);
        AutomationWait.Ms(0, cts.Token);
        Assert.True(watch.ElapsedMilliseconds < 1000, $"took {watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void Ms_BelowInfinite_ThrowsArgumentOutOfRange()
    {
        using var cts = new CancellationTokenSource();
        Assert.Throws<ArgumentOutOfRangeException>(() => AutomationWait.Ms(-2));
        Assert.Throws<ArgumentOutOfRangeException>(() => AutomationWait.Ms(-2, cts.Token));
    }

    [Fact]
    public void Seconds_Negative_ThrowsArgumentOutOfRange()
    {
        using var cts = new CancellationTokenSource();
        Assert.Throws<ArgumentOutOfRangeException>(() => AutomationWait.Seconds(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => AutomationWait.Seconds(-1, cts.Token));
    }

    [Fact]
    public void Ms_PreCancelledToken_ThrowsEvenForZero()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => AutomationWait.Ms(0, cts.Token));
    }
}

public class TimedCancellationTests
{
    [Fact]
    public void Token_IsCancelledAfterTheDelay()
    {
        using var cancel = new TimedCancellation(50);
        Assert.True(cancel.Token.WaitHandle.WaitOne(5000));
        Assert.True(cancel.Token.IsCancellationRequested);
    }

    [Fact]
    public void Dispose_BeforeTheDelay_NeverCancels()
    {
        var cancel = new TimedCancellation(200);
        var token = cancel.Token;
        cancel.Dispose();
        Thread.Sleep(400);
        Assert.False(token.IsCancellationRequested);
        cancel.Dispose();
    }

    [Fact]
    public void Dispose_FromATokenCallback_DoesNotDeadlock()
    {
        using var disposed = new ManualResetEventSlim();
        var cancel = new TimedCancellation(200);
        using var registration = cancel.Token.Register(() =>
        {
            cancel.Dispose();
            disposed.Set();
        });
        Assert.True(disposed.Wait(5000), "Dispose on the worker thread did not return");
        cancel.Dispose();
    }
}
