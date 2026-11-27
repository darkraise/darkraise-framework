using System.Collections.Concurrent;
using System.Diagnostics;
using Darkraise.Git.Watching;

namespace Darkraise.Tests.Git;

public sealed class ChangeDebouncerTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(3);

    private sealed class Recorder : IDisposable
    {
        private readonly Stopwatch _clock = Stopwatch.StartNew();

        public Recorder(TimeSpan debounce, TimeSpan? graceWindow = null) =>
            Debouncer = new ChangeDebouncer(debounce, kinds => Reports.Add((kinds, _clock.Elapsed)), graceWindow);

        public ChangeDebouncer Debouncer { get; }

        public BlockingCollection<(RepositoryChangeKind Kinds, TimeSpan At)> Reports { get; } = [];

        public RepositoryChangeKind Next()
        {
            Assert.True(Reports.TryTake(out var report, Wait), "no change was reported");
            return report.Kinds;
        }

        public void AssertQuiet(TimeSpan period) =>
            Assert.False(Reports.TryTake(out var report, period), $"unexpected report {report.Kinds}");

        public void Dispose() => Debouncer.Dispose();
    }

    // Far longer than any test step, so "inside the window" never depends on scheduling.
    private static readonly TimeSpan LongGrace = TimeSpan.FromSeconds(30);

    [Fact]
    public void A_late_notice_of_kinds_the_write_produced_folds_into_its_full_change()
    {
        using var recorder = new Recorder(TimeSpan.FromMilliseconds(50), LongGrace);
        var suppression = recorder.Debouncer.Suppress();
        recorder.Debouncer.Add(RepositoryChangeKind.Index | RepositoryChangeKind.Refs);

        suppression.Dispose();
        recorder.Debouncer.Add(RepositoryChangeKind.Index);

        Assert.Equal(RepositoryChangeKind.Full, recorder.Next());
        recorder.Debouncer.Add(RepositoryChangeKind.Refs);
        recorder.Debouncer.Add(RepositoryChangeKind.Index | RepositoryChangeKind.Refs);
        recorder.AssertQuiet(TimeSpan.FromMilliseconds(300));
    }

    [Fact]
    public void An_outside_work_tree_edit_after_an_index_only_write_is_reported()
    {
        using var recorder = new Recorder(TimeSpan.FromMilliseconds(50), LongGrace);
        var suppression = recorder.Debouncer.Suppress();
        recorder.Debouncer.Add(RepositoryChangeKind.Index);
        suppression.Dispose();
        Assert.Equal(RepositoryChangeKind.Full, recorder.Next());

        recorder.Debouncer.Add(RepositoryChangeKind.WorkingTree);
        var outside = recorder.Next();
        recorder.Debouncer.Add(RepositoryChangeKind.Index | RepositoryChangeKind.WorkingTree);
        var mixed = recorder.Next();

        Assert.Equal(RepositoryChangeKind.WorkingTree, outside);
        Assert.Equal(RepositoryChangeKind.Index | RepositoryChangeKind.WorkingTree, mixed);
    }

    [Fact]
    public void After_the_grace_window_a_kind_the_write_produced_is_reported_again()
    {
        using var recorder = new Recorder(TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(100));
        var suppression = recorder.Debouncer.Suppress();
        recorder.Debouncer.Add(RepositoryChangeKind.Index);
        suppression.Dispose();
        Assert.Equal(RepositoryChangeKind.Full, recorder.Next());
        Thread.Sleep(300);

        recorder.Debouncer.Add(RepositoryChangeKind.Index);

        Assert.Equal(RepositoryChangeKind.Index, recorder.Next());
    }

    [Fact]
    public void A_new_write_starts_its_own_record_of_kinds()
    {
        using var recorder = new Recorder(TimeSpan.FromMilliseconds(50), LongGrace);
        var first = recorder.Debouncer.Suppress();
        recorder.Debouncer.Add(RepositoryChangeKind.Refs);
        first.Dispose();
        Assert.Equal(RepositoryChangeKind.Full, recorder.Next());
        var second = recorder.Debouncer.Suppress();
        recorder.Debouncer.Add(RepositoryChangeKind.Index);
        second.Dispose();
        Assert.Equal(RepositoryChangeKind.Full, recorder.Next());

        recorder.Debouncer.Add(RepositoryChangeKind.Refs);

        Assert.Equal(RepositoryChangeKind.Refs, recorder.Next());
    }

    [Fact]
    public void A_burst_of_changes_is_reported_once_with_every_kind()
    {
        var clock = new ManualClock();
        var reports = new List<RepositoryChangeKind>();
        using var debouncer = new ChangeDebouncer(TimeSpan.FromMilliseconds(100), reports.Add, time: clock);

        for (var i = 0; i < 10; i++)
        {
            debouncer.Add(RepositoryChangeKind.Refs);
            debouncer.Add(RepositoryChangeKind.Head);
            debouncer.Add(RepositoryChangeKind.Index);
            debouncer.Add(RepositoryChangeKind.None);
        }
        clock.Advance(TimeSpan.FromMilliseconds(99));
        Assert.Empty(reports);
        clock.Advance(TimeSpan.FromMilliseconds(1));

        Assert.Equal(RepositoryChangeKind.Refs | RepositoryChangeKind.Head | RepositoryChangeKind.Index, Assert.Single(reports));
        clock.Advance(TimeSpan.FromMilliseconds(400));
        Assert.Single(reports);
    }

    [Fact]
    public void Changes_separated_by_a_quiet_interval_are_reported_separately()
    {
        using var recorder = new Recorder(TimeSpan.FromMilliseconds(50));

        recorder.Debouncer.Add(RepositoryChangeKind.Refs);
        Assert.Equal(RepositoryChangeKind.Refs, recorder.Next());
        recorder.Debouncer.Add(RepositoryChangeKind.WorkingTree);

        Assert.Equal(RepositoryChangeKind.WorkingTree, recorder.Next());
    }

    [Fact]
    public void A_stream_that_never_goes_quiet_is_still_reported()
    {
        var clock = new ManualClock();
        var reports = new List<TimeSpan>();
        var debounce = TimeSpan.FromMilliseconds(50);
        using var debouncer = new ChangeDebouncer(debounce, _ => reports.Add(clock.Elapsed), time: clock);

        while (clock.Elapsed < TimeSpan.FromMilliseconds(1500))
        {
            debouncer.Add(RepositoryChangeKind.WorkingTree);
            clock.Advance(TimeSpan.FromMilliseconds(20));
        }

        Assert.True(reports.Count >= 1, "nothing was reported while changes kept arriving");
        Assert.True(reports[0] <= debounce * ChangeDebouncer.MaxDelayFactor, $"first report at {reports[0]}");
    }

    [Fact]
    public void A_suppressed_write_reports_one_full_change_when_it_ends()
    {
        using var recorder = new Recorder(TimeSpan.FromMilliseconds(50));

        recorder.Debouncer.Add(RepositoryChangeKind.Head);
        var suppression = recorder.Debouncer.Suppress();
        recorder.Debouncer.Add(RepositoryChangeKind.Refs);
        recorder.Debouncer.Add(RepositoryChangeKind.Index);
        recorder.AssertQuiet(TimeSpan.FromMilliseconds(300));
        suppression.Dispose();

        Assert.Equal(RepositoryChangeKind.Full, recorder.Next());
        recorder.AssertQuiet(TimeSpan.FromMilliseconds(300));
    }

    [Fact]
    public void Nested_suppressions_end_with_the_last_one_and_a_second_dispose_is_ignored()
    {
        using var recorder = new Recorder(TimeSpan.FromMilliseconds(50));

        var outer = recorder.Debouncer.Suppress();
        var inner = recorder.Debouncer.Suppress();
        inner.Dispose();
        inner.Dispose();
        recorder.Debouncer.Add(RepositoryChangeKind.Refs);
        recorder.AssertQuiet(TimeSpan.FromMilliseconds(300));
        outer.Dispose();

        Assert.Equal(RepositoryChangeKind.Full, recorder.Next());
    }

    [Fact]
    public void A_nested_write_keeps_the_kinds_recorded_before_it()
    {
        using var recorder = new Recorder(TimeSpan.FromMilliseconds(50), LongGrace);
        var outer = recorder.Debouncer.Suppress();
        recorder.Debouncer.Add(RepositoryChangeKind.Refs);
        var inner = recorder.Debouncer.Suppress();
        recorder.Debouncer.Add(RepositoryChangeKind.Index);
        inner.Dispose();
        outer.Dispose();
        Assert.Equal(RepositoryChangeKind.Full, recorder.Next());

        recorder.Debouncer.Add(RepositoryChangeKind.Refs);
        recorder.Debouncer.Add(RepositoryChangeKind.Index);

        recorder.AssertQuiet(TimeSpan.FromMilliseconds(300));
    }

    [Fact]
    public void A_negative_grace_window_is_refused_and_zero_is_accepted()
    {
        var refused = Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ChangeDebouncer(TimeSpan.FromMilliseconds(50), _ => { }, TimeSpan.FromMilliseconds(-1))
        );
        using var zero = new ChangeDebouncer(TimeSpan.FromMilliseconds(50), _ => { }, TimeSpan.Zero);

        Assert.Equal("graceWindow", refused.ParamName);
    }

    // A report handler that stops inside the report until released, to hold a report in flight.
    private sealed class BlockingReports : IDisposable
    {
        private readonly ManualResetEventSlim _entered = new();
        private readonly ManualResetEventSlim _release = new();

        public BlockingReports() =>
            Debouncer = new ChangeDebouncer(
                TimeSpan.FromMilliseconds(20),
                kinds =>
                {
                    Reports.Add(kinds);
                    if (Reports.Count == 1)
                    {
                        _entered.Set();
                        _release.Wait(Wait);
                    }
                }
            );

        public ChangeDebouncer Debouncer { get; }

        public BlockingCollection<RepositoryChangeKind> Reports { get; } = [];

        public void WaitUntilInsideReport() => Assert.True(_entered.Wait(Wait), "the report never started");

        public void Release() => _release.Set();

        public void Dispose()
        {
            _release.Set();
            Debouncer.Dispose();
        }
    }

    [Fact]
    public async Task Suppress_waits_for_a_report_in_flight_and_no_report_starts_after_it()
    {
        using var reports = new BlockingReports();
        reports.Debouncer.Add(RepositoryChangeKind.Refs);
        reports.WaitUntilInsideReport();

        var suppressing = Task.Run(reports.Debouncer.Suppress);
        Thread.Sleep(300);
        Assert.False(suppressing.IsCompleted, "Suppress returned while a report was still running");
        reports.Release();
        var suppression = await suppressing.WaitAsync(Wait);
        reports.Debouncer.Add(RepositoryChangeKind.Head);
        Thread.Sleep(300);

        Assert.Equal(new[] { RepositoryChangeKind.Refs }, reports.Reports.ToArray());
        suppression.Dispose();
        Assert.True(SpinWait.SpinUntil(() => reports.Reports.Count == 2, Wait));
        Assert.Equal(RepositoryChangeKind.Full, reports.Reports.ToArray()[1]);
    }

    [Fact]
    public async Task Dispose_waits_for_a_report_in_flight_and_no_report_starts_after_it()
    {
        using var reports = new BlockingReports();
        reports.Debouncer.Add(RepositoryChangeKind.Refs);
        reports.WaitUntilInsideReport();

        var disposing = Task.Run(reports.Debouncer.Dispose);
        Thread.Sleep(300);
        Assert.False(disposing.IsCompleted, "Dispose returned while a report was still running");
        reports.Release();
        await disposing.WaitAsync(Wait);
        reports.Debouncer.Add(RepositoryChangeKind.Head);
        Thread.Sleep(300);

        Assert.Equal(new[] { RepositoryChangeKind.Refs }, reports.Reports.ToArray());
    }

    [Fact]
    public void Nothing_is_reported_after_dispose()
    {
        var recorder = new Recorder(TimeSpan.FromMilliseconds(50));
        var suppression = recorder.Debouncer.Suppress();

        recorder.Debouncer.Add(RepositoryChangeKind.Refs);
        recorder.Dispose();
        recorder.Debouncer.Add(RepositoryChangeKind.Head);
        suppression.Dispose();

        recorder.AssertQuiet(TimeSpan.FromMilliseconds(300));
        Assert.Throws<ObjectDisposedException>(() => recorder.Debouncer.Suppress());
    }

    [Fact]
    [Trait("Category", "Timing")]
    public void A_stream_that_keeps_arriving_inside_the_interval_is_reported_only_once_it_is_quiet()
    {
        using var recorder = new Recorder(TimeSpan.FromMilliseconds(400));

        for (var i = 0; i < 12; i++)
        {
            recorder.Debouncer.Add(RepositoryChangeKind.WorkingTree);
            Thread.Sleep(100);
        }

        Assert.Empty(recorder.Reports);
        Assert.Equal(RepositoryChangeKind.WorkingTree, recorder.Next());
        recorder.AssertQuiet(TimeSpan.FromMilliseconds(800));
    }

    private static void AwaitFull(Recorder recorder)
    {
        var elapsed = Stopwatch.StartNew();
        while (!recorder.Next().HasFlag(RepositoryChangeKind.Full))
            Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(5), "no Full report after a write");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(30_000)]
    public void Concurrent_adds_around_repeated_writes_leave_one_full_report_each_and_none_after_dispose(int graceMilliseconds)
    {
        const int Writes = 40;
        using var recorder = new Recorder(TimeSpan.FromMilliseconds(5), TimeSpan.FromMilliseconds(graceMilliseconds));
        var stop = false;
        var adders = Enumerable
            .Range(0, 4)
            .Select(index => new Thread(() =>
            {
                var kinds =
                    index % 2 == 0 ? RepositoryChangeKind.Refs | RepositoryChangeKind.Index : RepositoryChangeKind.WorkingTree;
                while (!Volatile.Read(ref stop))
                {
                    recorder.Debouncer.Add(kinds);
                    Thread.Yield();
                }
            })
            {
                IsBackground = true,
            })
            .ToList();
        foreach (var adder in adders)
            adder.Start();

        try
        {
            for (var write = 0; write < Writes; write++)
            {
                using (recorder.Debouncer.Suppress())
                    Thread.Sleep(1);
                AwaitFull(recorder);
            }

            recorder.Dispose();
            while (recorder.Reports.TryTake(out var late))
                Assert.False(late.Kinds.HasFlag(RepositoryChangeKind.Full), "A write produced a second Full report.");
        }
        finally
        {
            Volatile.Write(ref stop, true);
            foreach (var adder in adders)
                adder.Join(Wait);
        }

        Thread.Sleep(100);
        Assert.Empty(recorder.Reports);
    }

    // Timestamps and timers on a clock the test moves, so a loaded machine's late timer callbacks never decide a result.
    private sealed class ManualClock : TimeProvider
    {
        private readonly object _gate = new();
        private readonly List<ManualTimer> _timers = [];
        private long _now;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp()
        {
            lock (_gate)
                return _now;
        }

        public TimeSpan Elapsed => TimeSpan.FromTicks(GetTimestamp());

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(this, callback, state);
            timer.Change(dueTime, period);
            return timer;
        }

        // Fires each timer that falls due on the way, at its own due time, including one a callback re-arms.
        public void Advance(TimeSpan duration)
        {
            long target;
            lock (_gate)
                target = _now + duration.Ticks;
            while (true)
            {
                ManualTimer? next;
                lock (_gate)
                {
                    next = _timers.Where(timer => timer.Due <= target).MinBy(timer => timer.Due);
                    if (next is null)
                    {
                        _now = target;
                        return;
                    }
                    _now = Math.Max(_now, next.Due);
                    _timers.Remove(next);
                }
                next.Fire();
            }
        }

        private sealed class ManualTimer(ManualClock clock, TimerCallback callback, object? state) : ITimer
        {
            public long Due { get; private set; }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                lock (clock._gate)
                {
                    clock._timers.Remove(this);
                    if (dueTime == Timeout.InfiniteTimeSpan)
                        return true;
                    Due = clock._now + dueTime.Ticks;
                    clock._timers.Add(this);
                }
                return true;
            }

            public void Fire() => callback(state);

            public void Dispose()
            {
                lock (clock._gate)
                    clock._timers.Remove(this);
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }
}
