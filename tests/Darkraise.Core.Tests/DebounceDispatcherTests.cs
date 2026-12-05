using Darkraise;

namespace Darkraise.Tests;

public class DebounceDispatcherTests
{
    [Fact]
    public async Task DebounceAsync_CancelledDuringDelay_NextDebounceStillExecutes()
    {
        DebounceDispatcher<bool> dispatcher = new(300);
        using var cts = new CancellationTokenSource(50);

        var first = dispatcher.DebounceAsync(() => Task.FromResult(true), cts.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);

        // Regression: a cancelled wait used to leave the stale faulted task in the
        // dispatcher forever, so every later debounce returned it without executing.
        var executed = 0;
        var second = await dispatcher.DebounceAsync(() =>
        {
            Interlocked.Increment(ref executed);
            return Task.FromResult(true);
        });

        Assert.True(second);
        Assert.Equal(1, executed);
    }

    [Fact]
    public async Task DebounceAsync_CoalescesCallsWithinInterval()
    {
        DebounceDispatcher<int> dispatcher = new(150);

        var first = dispatcher.DebounceAsync(() => Task.FromResult(1));
        var second = dispatcher.DebounceAsync(() => Task.FromResult(2));

        Assert.Same(first, second);
        Assert.Equal(2, await first);
    }
}
