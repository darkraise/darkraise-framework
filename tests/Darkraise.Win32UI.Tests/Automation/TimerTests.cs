using Timer = Darkraise.Win32UI.Automation.Timer;

namespace Darkraise.Win32UI.Tests.Automation;

public class TimerTests
{
    [Fact]
    public void After_ThrowsOnNullCallback()
    {
        Assert.Throws<ArgumentNullException>(() => Timer.After(100, null!));
    }

    [Fact]
    public void Every_ThrowsOnNullCallback()
    {
        Assert.Throws<ArgumentNullException>(() => Timer.Every(100, null!));
    }

    [Fact]
    public void After_IsRunningInitially()
    {
        using var timer = Timer.After(5000, () => { });
        Assert.True(timer.IsRunning);
    }

    [Fact]
    public void Every_IsRunningInitially()
    {
        using var timer = Timer.Every(5000, () => { });
        Assert.True(timer.IsRunning);
    }

    [Fact]
    public void After_Interval()
    {
        using var timer = Timer.After(250, () => { });
        Assert.Equal(250, timer.Interval);
    }

    [Fact]
    public void Every_Interval()
    {
        using var timer = Timer.Every(300, () => { });
        Assert.Equal(300, timer.Interval);
    }

    [Fact]
    public void Stop_SetsIsRunningFalse()
    {
        using var timer = Timer.Every(5000, () => { });
        timer.Stop();
        Assert.False(timer.IsRunning);
    }

    [Fact]
    public void Dispose_SetsIsRunningFalse()
    {
        var timer = Timer.Every(5000, () => { });
        timer.Dispose();
        Assert.False(timer.IsRunning);
    }

    [Fact]
    public void Dispose_CanBeCalledMultipleTimes()
    {
        var timer = Timer.After(5000, () => { });
        timer.Dispose();
        timer.Dispose(); // should not throw
    }

    [Fact]
    public void Restart_SetsIsRunningTrue()
    {
        using var timer = Timer.Every(5000, () => { });
        timer.Stop();
        Assert.False(timer.IsRunning);
        timer.Restart();
        Assert.True(timer.IsRunning);
    }

    [Fact]
    public void Restart_WithNewInterval_UpdatesInterval()
    {
        using var timer = Timer.Every(5000, () => { });
        timer.Restart(200);
        Assert.Equal(200, timer.Interval);
        Assert.True(timer.IsRunning);
    }

    [Fact]
    public async Task After_FiresCallback()
    {
        var tcs = new TaskCompletionSource();
        using var timer = Timer.After(50, () => tcs.TrySetResult());

        var completed = await Task.WhenAny(tcs.Task, Task.Delay(2000));
        Assert.Equal(tcs.Task, completed);
    }

    [Fact]
    public async Task After_FiresOnlyOnce()
    {
        int count = 0;
        var fired = new TaskCompletionSource();
        using var timer = Timer.After(
            50,
            () =>
            {
                Interlocked.Increment(ref count);
                fired.TrySetResult();
            }
        );

        Assert.Same(fired.Task, await Task.WhenAny(fired.Task, Task.Delay(TimeSpan.FromSeconds(30))));
        await Task.Delay(300);
        Assert.Equal(1, Volatile.Read(ref count));
    }

    [Fact]
    public async Task After_StopsAfterFiring()
    {
        var tcs = new TaskCompletionSource();
        using var timer = Timer.After(50, () => tcs.TrySetResult());

        await tcs.Task;
        await Task.Delay(50); // give time for state to update
        Assert.False(timer.IsRunning);
    }

    [Fact]
    public async Task Every_FiresMultipleTimes()
    {
        int count = 0;
        var twice = new TaskCompletionSource();
        using var timer = Timer.Every(
            50,
            () =>
            {
                if (Interlocked.Increment(ref count) >= 2)
                    twice.TrySetResult();
            }
        );

        // Waits for the second firing instead of counting after a fixed delay: under full-suite load the thread pool
        // can run a 50 ms timer late enough that a 300 ms window saw only one firing.
        Assert.Same(twice.Task, await Task.WhenAny(twice.Task, Task.Delay(TimeSpan.FromSeconds(30))));
    }

    [Fact]
    public async Task Now_TriggersCallbackImmediately()
    {
        var tcs = new TaskCompletionSource();
        using var timer = Timer.Every(60_000, () => tcs.TrySetResult()); // very long interval

        timer.Now(); // trigger immediately

        // Now() dispatches through the thread pool, so this waits on the callback rather than
        // racing it: with the whole suite running in parallel the pool can be saturated and
        // grows by only a thread or two per second, which is enough to blow a short budget.
        await tcs.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task Stop_PreventsCallback()
    {
        int count = 0;
        using var timer = Timer.Every(50, () => Interlocked.Increment(ref count));

        timer.Stop();
        var countAtStop = count;
        await Task.Delay(200);

        Assert.Equal(countAtStop, count);
    }
}
