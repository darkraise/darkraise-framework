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

    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(100);

    private static Task<T> Bounded<T>(Task<T> task) => task.WaitAsync(TimeSpan.FromSeconds(10));

    private sealed class Counted(int number)
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public Task<int> Run()
        {
            Interlocked.Increment(ref _calls);
            return Task.FromResult(number);
        }
    }

    private sealed class Events
    {
        private readonly List<string> _events = [];

        public void Add(string name)
        {
            lock (_events)
                _events.Add(name);
        }

        public string[] Snapshot()
        {
            lock (_events)
                return [.. _events];
        }
    }

    private sealed class Gated(string name, int number, Events events, bool throws = false)
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<int> Run()
        {
            events.Add($"{name}-start");
            Started.TrySetResult();
            await Gate.Task;
            events.Add($"{name}-end");
            return throws ? throw new InvalidOperationException("boom") : number;
        }
    }

    private static async Task<(Task<int> Task, Gated First)> StartFirstAsync(
        DebounceDispatcher<int> dispatcher,
        ManualClock clock,
        Events events,
        bool throws = false
    )
    {
        var first = new Gated("first", 1, events, throws);
        var task = dispatcher.DebounceAsync(first.Run);
        await clock.AdvanceWhenArmedAsync(Interval);
        await first.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        return (task, first);
    }

    private static Func<Task<int>> Recorded(Events events, string name, int number) =>
        () =>
        {
            events.Add($"{name}-start");
            return Task.FromResult(number);
        };

    [Fact]
    public async Task Calls_within_the_interval_run_the_last_function_once()
    {
        var clock = new ManualClock();
        var dispatcher = new DebounceDispatcher<int>(100, clock);
        var f1 = new Counted(1);
        var f2 = new Counted(2);

        var t1 = dispatcher.DebounceAsync(f1.Run);
        await clock.AdvanceWhenArmedAsync(TimeSpan.FromMilliseconds(60));
        var t2 = dispatcher.DebounceAsync(f2.Run);

        Assert.Same(t1, t2);

        clock.Advance(TimeSpan.FromMilliseconds(40));
        await clock.AdvanceWhenArmedAsync(TimeSpan.FromMilliseconds(59));

        Assert.Equal(0, f1.Calls);
        Assert.Equal(0, f2.Calls);

        clock.Advance(TimeSpan.FromMilliseconds(1));

        Assert.Equal(2, await Bounded(t1));
        Assert.Equal(0, f1.Calls);
        Assert.Equal(1, f2.Calls);
    }

    [Fact]
    public async Task A_call_during_a_running_action_runs_afterwards_with_its_own_task()
    {
        var clock = new ManualClock();
        var dispatcher = new DebounceDispatcher<int>(100, clock);
        var events = new Events();
        var (t1, first) = await StartFirstAsync(dispatcher, clock, events);

        var t2 = dispatcher.DebounceAsync(Recorded(events, "second", 2));

        Assert.NotSame(t1, t2);
        Assert.False(t2.IsCompleted);

        first.Gate.SetResult();

        Assert.Equal(1, await Bounded(t1));

        await clock.AdvanceWhenArmedAsync(Interval);

        Assert.Equal(2, await Bounded(t2));
        Assert.Equal(["first-start", "first-end", "second-start"], events.Snapshot());
    }

    [Fact]
    public async Task A_call_during_a_running_action_runs_afterwards_through_Debounce()
    {
        var clock = new ManualClock();
        var dispatcher = new DebounceDispatcher(100, clock);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondRan = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        try
        {
            dispatcher.Debounce(() =>
            {
                started.TrySetResult();
                release.Wait(TimeSpan.FromSeconds(10));
            });
            await clock.AdvanceWhenArmedAsync(Interval);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));

            dispatcher.Debounce(() => secondRan.TrySetResult());
            await clock.AdvanceWhenArmedAsync(Interval);
            release.Set();

            await secondRan.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            release.Set();
        }
    }

    [Fact]
    public async Task A_late_call_never_starts_before_the_running_action_ends()
    {
        var clock = new ManualClock();
        var dispatcher = new DebounceDispatcher<int>(100, clock);
        var events = new Events();
        var (t1, first) = await StartFirstAsync(dispatcher, clock, events);

        var t2 = dispatcher.DebounceAsync(Recorded(events, "second", 2));
        await clock.AdvanceWhenArmedAsync(Interval);
        clock.Advance(TimeSpan.FromSeconds(10));
        await Task.Run(() => { });

        Assert.Equal(["first-start"], events.Snapshot());

        first.Gate.SetResult();

        Assert.Equal(2, await Bounded(t2));
        Assert.Equal(1, await Bounded(t1));
        Assert.Equal(["first-start", "first-end", "second-start"], events.Snapshot());
    }

    [Fact]
    public async Task Several_calls_during_a_running_action_lead_to_one_further_run()
    {
        var clock = new ManualClock();
        var dispatcher = new DebounceDispatcher<int>(100, clock);
        var (t1, first) = await StartFirstAsync(dispatcher, clock, new Events());
        var f2 = new Counted(2);
        var f3 = new Counted(3);
        var f4 = new Counted(4);

        var t2 = dispatcher.DebounceAsync(f2.Run);
        _ = dispatcher.DebounceAsync(f3.Run);
        var t4 = dispatcher.DebounceAsync(f4.Run);

        Assert.Same(t2, t4);

        first.Gate.SetResult();
        await Bounded(t1);
        await clock.AdvanceWhenArmedAsync(Interval);

        Assert.Equal(4, await Bounded(t4));
        Assert.Equal(0, f2.Calls);
        Assert.Equal(0, f3.Calls);
        Assert.Equal(1, f4.Calls);
        Assert.Equal(0, clock.Armed);
    }

    [Fact]
    public async Task Cancelling_the_latest_callers_token_ends_the_pending_cycle()
    {
        var clock = new ManualClock();
        var dispatcher = new DebounceDispatcher<int>(100, clock);
        var f1 = new Counted(1);
        var f2 = new Counted(2);
        var f3 = new Counted(3);
        using var cts = new CancellationTokenSource();

        var t1 = dispatcher.DebounceAsync(f1.Run);
        var t2 = dispatcher.DebounceAsync(f2.Run, cts.Token);
        await clock.AdvanceWhenArmedAsync(TimeSpan.FromMilliseconds(10));
        cts.Cancel();

        await clock.WaitUntilDisarmedAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Bounded(t1));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Bounded(t2));

        var t3 = dispatcher.DebounceAsync(f3.Run);
        await clock.AdvanceWhenArmedAsync(Interval);

        Assert.Equal(3, await Bounded(t3));
        Assert.Equal(0, f1.Calls);
        Assert.Equal(0, f2.Calls);
    }

    [Fact]
    public async Task Cancelling_a_replaced_callers_token_cancels_only_that_caller()
    {
        var clock = new ManualClock();
        var dispatcher = new DebounceDispatcher<int>(100, clock);
        var f1 = new Counted(1);
        var f2 = new Counted(2);
        using var cts = new CancellationTokenSource();

        var t1 = dispatcher.DebounceAsync(f1.Run, cts.Token);
        var t2 = dispatcher.DebounceAsync(f2.Run);
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Bounded(t1));
        Assert.False(t2.IsCompleted);

        await clock.AdvanceWhenArmedAsync(Interval);

        Assert.Equal(2, await Bounded(t2));
        Assert.Equal(0, f1.Calls);
    }

    [Fact]
    public async Task A_call_with_a_cancelled_token_is_refused_and_changes_nothing()
    {
        var clock = new ManualClock();
        var dispatcher = new DebounceDispatcher<int>(100, clock);
        var f1 = new Counted(1);
        var f2 = new Counted(2);

        var t1 = dispatcher.DebounceAsync(f1.Run);
        await clock.AdvanceWhenArmedAsync(TimeSpan.FromMilliseconds(60));
        var t2 = dispatcher.DebounceAsync(f2.Run, new CancellationToken(canceled: true));

        Assert.True(t2.IsCanceled);

        clock.Advance(TimeSpan.FromMilliseconds(40));

        Assert.Equal(1, await Bounded(t1));
        Assert.Equal(0, f2.Calls);
    }

    [Theory]
    [InlineData("throws")]
    [InlineData("faulted task")]
    public async Task A_function_that_throws_faults_its_callers_and_the_next_call_runs(string kind)
    {
        var clock = new ManualClock();
        var dispatcher = new DebounceDispatcher<int>(100, clock);
        var f2 = new Counted(2);
        Func<Task<int>> boom =
            kind == "throws"
                ? () => throw new InvalidOperationException("boom")
                : () => Task.FromException<int>(new InvalidOperationException("boom"));

        var t1 = dispatcher.DebounceAsync(boom);
        await clock.AdvanceWhenArmedAsync(Interval);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Bounded(t1));
        Assert.Equal("boom", error.Message);

        var t2 = dispatcher.DebounceAsync(f2.Run);
        await clock.AdvanceWhenArmedAsync(Interval);

        Assert.Equal(2, await Bounded(t2));
    }

    [Fact]
    public async Task A_call_made_while_a_throwing_function_runs_still_runs()
    {
        var clock = new ManualClock();
        var dispatcher = new DebounceDispatcher<int>(100, clock);
        var (t1, first) = await StartFirstAsync(dispatcher, clock, new Events(), throws: true);
        var f2 = new Counted(2);

        var t2 = dispatcher.DebounceAsync(f2.Run);
        first.Gate.SetResult();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Bounded(t1));
        Assert.Equal("boom", error.Message);

        await clock.AdvanceWhenArmedAsync(Interval);

        Assert.Equal(2, await Bounded(t2));
    }
}
