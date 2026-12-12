using System.Globalization;
using Darkraise.Testing.Running;

namespace Darkraise.Tests.Testing.Running;

public sealed class TimeoutTests
{
    [Fact]
    public async Task A_cooperative_body_fails_at_its_limit_and_the_run_goes_on()
    {
        ManualClock clock = new();
        TaskCompletionSource entered = NewSignal();
        TestCase[] cases = [Cooperative("limited", entered, TimeSpan.FromSeconds(30)), Passing("after")];

        Task<TestRunSummary> run = Start(cases, new TestRunOptions { Workers = 1 }, clock);
        await entered.Task.WaitAsync(RunProbe.Limit);
        clock.Advance(TimeSpan.FromSeconds(30));
        TestRunSummary summary = await run.WaitAsync(RunProbe.Limit);

        Assert.Equal((TestOutcome.Failed, "timed out after 30 s"), (summary.Results[0].Outcome, summary.Results[0].Message));
        Assert.Equal(TestOutcome.Passed, summary.Results[1].Outcome);
        Assert.False(summary.EndedEarly);
    }

    [Fact]
    public async Task The_default_limit_is_600_seconds_and_zero_removes_it()
    {
        ManualClock clock = new();
        TaskCompletionSource entered = NewSignal();
        Task<TestRunSummary> run = Start([Cooperative("default", entered, null)], new TestRunOptions(), clock);
        await entered.Task.WaitAsync(RunProbe.Limit);
        clock.Advance(TimeSpan.FromSeconds(599));
        await Task.Delay(100);
        Assert.False(run.IsCompleted);
        clock.Advance(TimeSpan.FromSeconds(1));
        TestRunSummary limited = await run.WaitAsync(RunProbe.Limit);

        ManualClock unlimitedClock = new();
        TaskCompletionSource started = NewSignal();
        TaskCompletionSource release = NewSignal();
        TestCase unlimited = new()
        {
            Id = "unlimited",
            Body = async context =>
            {
                started.TrySetResult();
                await release.Task.WaitAsync(context.CancellationToken);
            },
        };
        Task<TestRunSummary> second = Start([unlimited], new TestRunOptions { DefaultTimeout = TimeSpan.Zero }, unlimitedClock);
        await started.Task.WaitAsync(RunProbe.Limit);
        unlimitedClock.Advance(TimeSpan.FromSeconds(100_000));
        await Task.Delay(100);
        Assert.False(second.IsCompleted);
        release.TrySetResult();
        TestRunSummary free = await second.WaitAsync(RunProbe.Limit);

        Assert.Equal((TestOutcome.Failed, "timed out after 600 s"), (limited.Results[0].Outcome, limited.Results[0].Message));
        Assert.Equal(TestOutcome.Passed, free.Results[0].Outcome);
    }

    [Fact]
    public async Task A_fractional_limit_is_printed_in_the_invariant_culture()
    {
        CultureInfo culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            ManualClock clock = new();
            TaskCompletionSource entered = NewSignal();
            Task<TestRunSummary> run = Start(
                [Cooperative("fraction", entered, TimeSpan.FromMilliseconds(1500))],
                new TestRunOptions(),
                clock
            );
            await entered.Task.WaitAsync(RunProbe.Limit);
            clock.Advance(TimeSpan.FromMilliseconds(1500));
            TestRunSummary summary = await run.WaitAsync(RunProbe.Limit);

            Assert.Equal("timed out after 1.5 s", summary.Results[0].Message);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public async Task A_body_that_will_not_stop_ends_the_run()
    {
        ManualResetEventSlim gate = new();
        StringWriter error = new();
        TestCase[] cases =
        [
            new()
            {
                Id = "blocked",
                Group = "g1",
                Timeout = TimeSpan.FromMilliseconds(100),
                Body = _ => Block(gate),
            },
            new()
            {
                Id = "stuck",
                Group = "g2",
                Body = _ => Block(gate),
            },
            new()
            {
                Id = "polite",
                Group = "g3",
                Body = async context => await Task.Delay(Timeout.Infinite, context.CancellationToken),
            },
            Passing("later1", "g4"),
            Passing("later2", "g5"),
        ];
        TestRunOptions options = new()
        {
            Workers = 3,
            // On the real clock: polite must record its cancellation within one grace period on a loaded runner.
            GracePeriod = TimeSpan.FromSeconds(1),
            DefaultTimeout = TimeSpan.Zero,
        };

        TestRunSummary summary;
        try
        {
            summary = await TestRunner
                .RunAsync(cases, options, new StringWriter(), error, TimeProvider.System, default)
                .WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            gate.Set();
        }

        const string Reason = "the run ended: blocked did not stop after its timeout";
        Assert.True(summary.EndedEarly);
        Assert.Equal(
            [
                (TestOutcome.Failed, "timed out after 0.1 s"),
                (TestOutcome.Failed, "the run ended while this test was running"),
                (TestOutcome.NotRun, Reason),
                (TestOutcome.NotRun, Reason),
                (TestOutcome.NotRun, Reason),
            ],
            summary.Results.Select(r => (r.Outcome, r.Message))
        );
        Assert.Equal(
            ["start blocked", "start polite", "start stuck"],
            error.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal)
        );
        Assert.Equal((0, 2, 0, 3), (summary.Passed, summary.Failed, summary.Skipped, summary.NotRun));

        // The released bodies return on threads the run abandoned; the process must survive them.
        await Task.Delay(200);
        Assert.Equal(TestOutcome.Failed, summary.Results[1].Outcome);
    }

    [Fact]
    public async Task A_late_return_is_marked_timed_out()
    {
        TestCase[] cases =
        [
            new()
            {
                Id = "late",
                Timeout = TimeSpan.FromMilliseconds(50),
                Body = async context =>
                {
                    try
                    {
                        await Task.Delay(Timeout.Infinite, context.CancellationToken);
                    }
                    catch (OperationCanceledException) { }
                },
            },
            new() { Id = "throws", Body = _ => throw new TestFailedException("no") },
        ];

        TestRunSummary summary = await Start(cases, new TestRunOptions { Workers = 2 }, TimeProvider.System)
            .WaitAsync(RunProbe.Limit);

        Assert.Equal(
            (TestOutcome.Failed, true, "timed out after 0.05 s"),
            (summary.Results[0].Outcome, summary.Results[0].TimedOut, summary.Results[0].Message)
        );
        Assert.Equal((TestOutcome.Failed, false), (summary.Results[1].Outcome, summary.Results[1].TimedOut));
    }

    [Fact]
    public async Task A_body_that_never_stops_is_marked_timed_out_and_names_the_end()
    {
        ManualResetEventSlim gate = new();
        TestCase[] cases =
        [
            new()
            {
                Id = "blocked",
                Timeout = TimeSpan.FromMilliseconds(50),
                Body = _ => Block(gate),
            },
        ];
        TestRunOptions options = new() { Workers = 1, GracePeriod = TimeSpan.FromMilliseconds(50) };

        TestRunSummary summary;
        try
        {
            summary = await Start(cases, options, TimeProvider.System).WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            gate.Set();
        }

        Assert.Equal(
            (TestOutcome.Failed, true, "timed out after 0.05 s"),
            (summary.Results[0].Outcome, summary.Results[0].TimedOut, summary.Results[0].Message)
        );
        Assert.True(summary.EndedEarly);
        Assert.Equal("the run ended: blocked did not stop after its timeout", summary.EndReason);
    }

    [Fact]
    public async Task Cancelling_the_run_ends_it_early()
    {
        using CancellationTokenSource cancel = new();
        TestCase[] cases =
        [
            new()
            {
                Id = "cancels",
                Body = _ =>
                {
                    cancel.Cancel();
                    return ValueTask.CompletedTask;
                },
            },
            Passing("second"),
            Passing("third"),
        ];
        StringWriter output = new();

        TestRunSummary summary = await TestRunner
            .RunAsync(cases, new TestRunOptions { Workers = 1 }, output, new StringWriter(), TimeProvider.System, cancel.Token)
            .WaitAsync(RunProbe.Limit);

        Assert.True(summary.EndedEarly);
        Assert.Equal(
            [
                (TestOutcome.Passed, (string?)null),
                (TestOutcome.NotRun, "the run was cancelled"),
                (TestOutcome.NotRun, "the run was cancelled"),
            ],
            summary.Results.Select(r => (r.Outcome, r.Message))
        );
        Assert.EndsWith("result: 1 passed, 0 failed, 2 not run\n", output.ToString());
    }

    [Theory]
    [InlineData(false, TestOutcome.NotRun, "the run was cancelled")]
    [InlineData(true, TestOutcome.Passed, null)]
    public async Task A_case_cancelled_by_the_run_is_not_run(bool returnsNormally, TestOutcome outcome, string? message)
    {
        using CancellationTokenSource cancel = new();
        TaskCompletionSource entered = NewSignal();
        TestCase[] cases =
        [
            new()
            {
                Id = "awaits",
                Body = async context =>
                {
                    entered.TrySetResult();
                    try
                    {
                        await Task.Delay(Timeout.Infinite, context.CancellationToken);
                    }
                    catch (OperationCanceledException) when (returnsNormally) { }
                },
            },
        ];

        Task<TestRunSummary> run = TestRunner.RunAsync(
            cases,
            new TestRunOptions(),
            new StringWriter(),
            new StringWriter(),
            TimeProvider.System,
            cancel.Token
        );
        await entered.Task.WaitAsync(RunProbe.Limit);
        await cancel.CancelAsync();
        TestRunSummary summary = await run.WaitAsync(RunProbe.Limit);

        Assert.True(summary.EndedEarly);
        Assert.Equal((outcome, message), (summary.Results[0].Outcome, summary.Results[0].Message));
    }

    [Fact]
    public async Task A_timed_out_group_is_released_only_when_its_body_returns()
    {
        ManualClock clock = new();
        TaskCompletionSource entered = NewSignal();
        TaskCompletionSource release = NewSignal();
        List<string> events = [];
        TestCase[] cases =
        [
            new()
            {
                Id = "first",
                Group = "g",
                Timeout = TimeSpan.FromSeconds(10),
                Body = async context =>
                {
                    entered.TrySetResult();
                    try
                    {
                        await Task.Delay(Timeout.Infinite, context.CancellationToken);
                    }
                    catch (OperationCanceledException) { }
                    await release.Task.WaitAsync(RunProbe.Limit);
                    lock (events)
                        events.Add("first returned");
                },
            },
            new()
            {
                Id = "second",
                Group = "g",
                Body = _ =>
                {
                    lock (events)
                        events.Add("second started");
                    return ValueTask.CompletedTask;
                },
            },
        ];

        Task<TestRunSummary> run = Start(cases, new TestRunOptions { Workers = 2 }, clock);
        await entered.Task.WaitAsync(RunProbe.Limit);
        clock.Advance(TimeSpan.FromSeconds(10));
        await Task.Delay(200);
        lock (events)
            Assert.Empty(events);
        release.TrySetResult();
        TestRunSummary summary = await run.WaitAsync(RunProbe.Limit);

        Assert.Equal(["first returned", "second started"], events);
        Assert.Equal((TestOutcome.Failed, "timed out after 10 s"), (summary.Results[0].Outcome, summary.Results[0].Message));
        Assert.Equal(TestOutcome.Passed, summary.Results[1].Outcome);
        Assert.False(summary.EndedEarly);
    }

    [Fact]
    public async Task A_writer_that_throws_on_a_timer_thread_fails_the_run()
    {
        ManualResetEventSlim gate = new();
        TestCase[] cases =
        [
            new()
            {
                Id = "blocked",
                Timeout = TimeSpan.FromMilliseconds(100),
                Body = _ => Block(gate),
            },
        ];
        TestRunOptions options = new() { GracePeriod = TimeSpan.FromMilliseconds(100) };

        try
        {
            IOException error = await Assert.ThrowsAsync<IOException>(() =>
                TestRunner
                    .RunAsync(cases, options, new FailingWriter(), new StringWriter(), TimeProvider.System, default)
                    .WaitAsync(TimeSpan.FromSeconds(10))
            );
            Assert.Equal("the output is gone", error.Message);
        }
        finally
        {
            gate.Set();
        }
    }

    [Fact]
    public async Task Cancelling_the_run_returns_while_a_body_still_handles_the_cancellation()
    {
        using CancellationTokenSource cancel = new();
        TaskCompletionSource entered = NewSignal();
        ManualResetEventSlim cleanup = new();
        TestCase[] cases =
        [
            new()
            {
                Id = "slow-cleanup",
                Body = async context =>
                {
                    entered.TrySetResult();
                    try
                    {
                        await Task.Delay(Timeout.Infinite, context.CancellationToken);
                    }
                    catch (OperationCanceledException)
                    {
                        cleanup.Wait(RunProbe.Limit);
                    }
                },
            },
        ];

        Task<TestRunSummary> run = TestRunner.RunAsync(
            cases,
            new TestRunOptions(),
            new StringWriter(),
            new StringWriter(),
            TimeProvider.System,
            cancel.Token
        );
        await entered.Task.WaitAsync(RunProbe.Limit);
        Task cancelling = Task.Run(cancel.Cancel);
        await cancelling.WaitAsync(TimeSpan.FromSeconds(5));
        cleanup.Set();
        TestRunSummary summary = await run.WaitAsync(RunProbe.Limit);

        Assert.True(summary.EndedEarly);
        Assert.Equal(TestOutcome.Passed, summary.Results[0].Outcome);
    }

    [Fact]
    public async Task A_failed_run_stops_its_cases_and_writes_nothing_after_the_failure()
    {
        TaskCompletionSource entered = NewSignal();
        TaskCompletionSource cancelled = NewSignal();
        TestCase[] cases =
        [
            new()
            {
                Id = "running",
                Body = async context =>
                {
                    entered.TrySetResult();
                    try
                    {
                        await Task.Delay(Timeout.Infinite, context.CancellationToken);
                    }
                    finally
                    {
                        cancelled.TrySetResult();
                    }
                },
            },
            Passing("second"),
        ];
        StringWriter output = new();
        StartFailingWriter error = new("start second\n", entered.Task);

        await Assert.ThrowsAsync<IOException>(() =>
            TestRunner
                .RunAsync(
                    cases,
                    new TestRunOptions { Workers = 2, DefaultTimeout = TimeSpan.Zero },
                    output,
                    error,
                    TimeProvider.System,
                    default
                )
                .WaitAsync(RunProbe.Limit)
        );
        await cancelled.Task.WaitAsync(RunProbe.Limit);
        await Task.Delay(200);

        Assert.Equal("", output.ToString());
        Assert.Equal("start running\n", error.ToString());
    }

    [Fact]
    public async Task A_limit_that_falls_due_after_the_run_failed_arms_nothing_and_writes_nothing()
    {
        ManualClock clock = new();
        ManualResetEventSlim gate = new();
        TaskCompletionSource entered = NewSignal();
        TestCase[] cases =
        [
            new()
            {
                Id = "blocked",
                Timeout = TimeSpan.FromSeconds(30),
                Body = _ =>
                {
                    entered.TrySetResult();
                    return Block(gate);
                },
            },
            Passing("second"),
        ];
        StringWriter output = new();
        StartFailingWriter error = new("start second\n", entered.Task);

        try
        {
            await Assert.ThrowsAsync<IOException>(() =>
                TestRunner
                    .RunAsync(cases, new TestRunOptions { Workers = 2 }, output, error, clock, default)
                    .WaitAsync(RunProbe.Limit)
            );
            Assert.Equal(1, clock.Armed);
            clock.Advance(TimeSpan.FromSeconds(30));
            Assert.Equal(0, clock.Armed);
            clock.Advance(TimeSpan.FromHours(1));

            Assert.Equal("", output.ToString());
            Assert.Equal("start blocked\n", error.ToString());
        }
        finally
        {
            gate.Set();
        }
    }

    [Fact]
    public async Task A_grace_period_that_falls_due_after_its_body_returned_does_not_end_the_run()
    {
        ManualClock clock = new() { FiresDisposedTimers = true };
        TaskCompletionSource limitedEntered = NewSignal();
        TaskCompletionSource otherEntered = NewSignal();
        TaskCompletionSource release = NewSignal();
        TestCase[] cases =
        [
            new()
            {
                Id = "limited",
                Timeout = TimeSpan.FromSeconds(10),
                Body = async context =>
                {
                    limitedEntered.TrySetResult();
                    try
                    {
                        await Task.Delay(Timeout.Infinite, context.CancellationToken);
                    }
                    catch (OperationCanceledException) { }
                },
            },
            new()
            {
                Id = "other",
                Body = async _ =>
                {
                    otherEntered.TrySetResult();
                    await release.Task.WaitAsync(RunProbe.Limit);
                },
            },
        ];
        SignallingWriter output = new("FAIL limited ");

        Task<TestRunSummary> run = TestRunner.RunAsync(
            cases,
            new TestRunOptions { Workers = 2, DefaultTimeout = TimeSpan.Zero },
            output,
            new StringWriter(),
            clock,
            default
        );
        await Task.WhenAll(limitedEntered.Task, otherEntered.Task).WaitAsync(RunProbe.Limit);
        clock.Advance(TimeSpan.FromSeconds(10));
        await output.Seen.WaitAsync(RunProbe.Limit);
        clock.Advance(TimeSpan.FromSeconds(5));
        release.TrySetResult();
        TestRunSummary summary = await run.WaitAsync(RunProbe.Limit);

        Assert.False(summary.EndedEarly);
        Assert.Equal((TestOutcome.Failed, "timed out after 10 s"), (summary.Results[0].Outcome, summary.Results[0].Message));
        Assert.Equal(TestOutcome.Passed, summary.Results[1].Outcome);
    }

    private sealed class SignallingWriter(string prefix) : StringWriter
    {
        private readonly TaskCompletionSource seen = NewSignal();

        public Task Seen => seen.Task;

        public override void Write(string? value)
        {
            base.Write(value);
            if (value is not null && value.StartsWith(prefix, StringComparison.Ordinal))
                seen.TrySetResult();
        }
    }

    private sealed class StartFailingWriter(string line, Task after) : StringWriter
    {
        public override void Write(string? value)
        {
            if (value == line)
            {
                after.Wait(RunProbe.Limit);
                throw new IOException("the error stream is gone");
            }
            base.Write(value);
        }
    }

    private sealed class FailingWriter : StringWriter
    {
        public override void Write(string? value)
        {
            if (value is not null && value.StartsWith("FAIL ", StringComparison.Ordinal))
                throw new IOException("the output is gone");
            base.Write(value);
        }
    }

    [Theory]
    [InlineData(99, false)]
    [InlineData(100, true)]
    [InlineData(101, true)]
    public async Task Completion_checks_the_deadline_even_if_the_timer_is_delayed(int milliseconds, bool timedOut)
    {
        DeferredClock clock = new();
        TestCase test = new()
        {
            Id = "slow",
            Timeout = TimeSpan.FromMilliseconds(100),
            Body = _ =>
            {
                clock.Elapsed = TimeSpan.FromMilliseconds(milliseconds);
                return default;
            },
        };
        TestRunSummary summary = await Start([test], new TestRunOptions(), clock);
        var result = Assert.Single(summary.Results);
        Assert.Equal(timedOut, result.TimedOut);
        Assert.Equal(timedOut ? TestOutcome.Failed : TestOutcome.Passed, result.Outcome);
    }

    private sealed class DeferredClock : TimeProvider
    {
        public TimeSpan Elapsed { get; set; }
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Elapsed.Ticks;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            base.CreateTimer(callback, state, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static ValueTask Block(ManualResetEventSlim gate)
    {
        gate.Wait();
        return ValueTask.CompletedTask;
    }

    private static TestCase Passing(string id, string? group = null) =>
        new()
        {
            Id = id,
            Group = group,
            Body = _ => ValueTask.CompletedTask,
        };

    private static TestCase Cooperative(string id, TaskCompletionSource entered, TimeSpan? limit) =>
        new()
        {
            Id = id,
            Timeout = limit,
            Body = async context =>
            {
                entered.TrySetResult();
                await Task.Delay(Timeout.Infinite, context.CancellationToken);
            },
        };

    private static Task<TestRunSummary> Start(IReadOnlyList<TestCase> cases, TestRunOptions options, TimeProvider clock) =>
        TestRunner.RunAsync(cases, options, new StringWriter(), new StringWriter(), clock, default);
}
