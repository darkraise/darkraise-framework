using System.Collections.Concurrent;
using Darkraise.Git.Watching;

namespace Darkraise.Tests.Git;

public sealed class ChangeDebouncerTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(3);

    private sealed class Recorder : IDisposable
    {
        private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(10);
        private readonly TimeSpan _debounce;

        public Recorder(TimeSpan debounce, TimeSpan? graceWindow = null, bool reportFullAfterWrite = true)
        {
            _debounce = debounce;
            Debouncer = new ChangeDebouncer(
                debounce,
                kinds => Reports.Add((kinds, Clock.Elapsed)),
                graceWindow,
                Clock,
                reportFullAfterWrite
            );
        }

        public ManualClock Clock { get; } = new();

        public ChangeDebouncer Debouncer { get; }

        public BlockingCollection<(RepositoryChangeKind Kinds, TimeSpan At)> Reports { get; } = [];

        public RepositoryChangeKind Next()
        {
            var limit = Clock.Elapsed + _debounce * ChangeDebouncer.MaxDelayFactor;
            (RepositoryChangeKind Kinds, TimeSpan At) report;
            while (!Reports.TryTake(out report))
            {
                Assert.True(Clock.Elapsed < limit, "no change was reported");
                Clock.Advance(Step);
            }
            return report.Kinds;
        }

        public void AssertQuiet(TimeSpan period)
        {
            var end = Clock.Elapsed + period;
            while (true)
            {
                Assert.False(Reports.TryTake(out var report), $"unexpected report {report.Kinds}");
                if (Clock.Elapsed >= end)
                    return;
                var remaining = end - Clock.Elapsed;
                Clock.Advance(remaining < Step ? remaining : Step);
            }
        }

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

    // An event the ignore filter parked before the write and released during it is no echo of the write, so it must not
    // turn an outside edit of its kind into one.
    [Fact]
    public void A_change_heard_before_a_write_and_added_during_it_is_observed_but_not_an_echo()
    {
        using var recorder = new Recorder(TimeSpan.FromMilliseconds(50), LongGrace);
        var heard = recorder.Clock.GetTimestamp();
        recorder.Clock.Advance(TimeSpan.FromMilliseconds(10));
        var suppression = recorder.Debouncer.Suppress();
        recorder.Debouncer.Add(RepositoryChangeKind.WorkingTree, heard);
        suppression.Dispose();
        Assert.Equal(RepositoryChangeKind.Full, recorder.Next());

        recorder.Debouncer.Add(RepositoryChangeKind.WorkingTree);

        Assert.Equal(RepositoryChangeKind.WorkingTree, suppression.Observed);
        Assert.Equal(RepositoryChangeKind.WorkingTree, recorder.Next());
    }

    [Fact]
    public void A_change_heard_before_a_write_and_added_after_it_is_reported()
    {
        using var recorder = new Recorder(TimeSpan.FromMilliseconds(50), LongGrace);
        var heard = recorder.Clock.GetTimestamp();
        recorder.Clock.Advance(TimeSpan.FromMilliseconds(10));
        var suppression = recorder.Debouncer.Suppress();
        recorder.Debouncer.Add(RepositoryChangeKind.Index);
        suppression.Dispose();
        Assert.Equal(RepositoryChangeKind.Full, recorder.Next());

        recorder.Debouncer.Add(RepositoryChangeKind.Index, heard);

        Assert.Equal(RepositoryChangeKind.Index, recorder.Next());
    }

    [Fact]
    public void A_change_heard_during_a_write_still_folds_into_its_full_change()
    {
        using var recorder = new Recorder(TimeSpan.FromMilliseconds(50), LongGrace);
        var suppression = recorder.Debouncer.Suppress();
        recorder.Clock.Advance(TimeSpan.FromMilliseconds(10));
        var heard = recorder.Clock.GetTimestamp();
        recorder.Clock.Advance(TimeSpan.FromMilliseconds(10));
        recorder.Debouncer.Add(RepositoryChangeKind.WorkingTree, heard);
        suppression.Dispose();
        Assert.Equal(RepositoryChangeKind.Full, recorder.Next());

        recorder.Debouncer.Add(RepositoryChangeKind.WorkingTree);
        recorder.Debouncer.Add(RepositoryChangeKind.WorkingTree, heard);

        recorder.AssertQuiet(TimeSpan.FromMilliseconds(300));
    }

    [Fact]
    public void After_the_grace_window_a_kind_the_write_produced_is_reported_again()
    {
        using var recorder = new Recorder(TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(100));
        var suppression = recorder.Debouncer.Suppress();
        recorder.Debouncer.Add(RepositoryChangeKind.Index);
        suppression.Dispose();
        Assert.Equal(RepositoryChangeKind.Full, recorder.Next());
        recorder.Clock.Advance(TimeSpan.FromMilliseconds(300));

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

    // A report handler that stops inside the report until released, to hold a report in flight. The report runs on a
    // thread of its own that advances a manual clock, so a busy thread pool cannot delay it.
    private sealed class BlockingReports : IDisposable
    {
        private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(20);
        private readonly ManualResetEventSlim _entered = new();
        private readonly ManualResetEventSlim _release = new();
        private Thread? _reporter;

        public BlockingReports() =>
            Debouncer = new ChangeDebouncer(
                Debounce,
                kinds =>
                {
                    Reports.Add(kinds);
                    if (Reports.Count == 1)
                    {
                        _entered.Set();
                        _release.Wait(Wait);
                    }
                },
                time: Clock
            );

        public ManualClock Clock { get; } = new();

        public ChangeDebouncer Debouncer { get; }

        public BlockingCollection<RepositoryChangeKind> Reports { get; } = [];

        public void HoldReportInFlight(RepositoryChangeKind kinds)
        {
            Debouncer.Add(kinds);
            _reporter = new Thread(() => Clock.Advance(Debounce)) { IsBackground = true };
            _reporter.Start();
            Assert.True(_entered.Wait(Wait), "the report never started");
        }

        public void Release()
        {
            _release.Set();
            Assert.True(_reporter?.Join(Wait) ?? true, "the report never returned");
        }

        public void AdvancePastDebounce() => Clock.Advance(Debounce * ChangeDebouncer.MaxDelayFactor);

        public void Dispose()
        {
            _release.Set();
            _reporter?.Join(Wait);
            Debouncer.Dispose();
        }
    }

    [Fact]
    public void Suppress_waits_for_a_report_in_flight_and_no_report_starts_after_it()
    {
        using var reports = new BlockingReports();
        reports.HoldReportInFlight(RepositoryChangeKind.Refs);

        ChangeDebouncer.Suppression? suppression = null;
        var suppressing = new Thread(() => suppression = reports.Debouncer.Suppress()) { IsBackground = true };
        suppressing.Start();
        Thread.Sleep(300);
        Assert.True(suppressing.IsAlive, "Suppress returned while a report was still running");
        reports.Release();
        Assert.True(suppressing.Join(Wait), "Suppress never returned");
        reports.Debouncer.Add(RepositoryChangeKind.Head);
        reports.AdvancePastDebounce();

        Assert.Equal(new[] { RepositoryChangeKind.Refs }, reports.Reports.ToArray());
        suppression!.Dispose();
        reports.AdvancePastDebounce();
        Assert.Equal(new[] { RepositoryChangeKind.Refs, RepositoryChangeKind.Full }, reports.Reports.ToArray());
    }

    [Fact]
    public void Dispose_waits_for_a_report_in_flight_and_no_report_starts_after_it()
    {
        using var reports = new BlockingReports();
        reports.HoldReportInFlight(RepositoryChangeKind.Refs);

        var disposing = new Thread(reports.Debouncer.Dispose) { IsBackground = true };
        disposing.Start();
        Thread.Sleep(300);
        Assert.True(disposing.IsAlive, "Dispose returned while a report was still running");
        reports.Release();
        Assert.True(disposing.Join(Wait), "Dispose never returned");
        reports.Debouncer.Add(RepositoryChangeKind.Head);
        reports.AdvancePastDebounce();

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
    public void A_stream_that_keeps_arriving_inside_the_interval_is_reported_only_once_it_is_quiet()
    {
        using var recorder = new Recorder(TimeSpan.FromMilliseconds(400));

        for (var i = 0; i < 12; i++)
        {
            recorder.Debouncer.Add(RepositoryChangeKind.WorkingTree);
            recorder.Clock.Advance(TimeSpan.FromMilliseconds(100));
        }

        Assert.Empty(recorder.Reports);
        Assert.Equal(RepositoryChangeKind.WorkingTree, recorder.Next());
        recorder.AssertQuiet(TimeSpan.FromMilliseconds(800));
    }

    private static void AwaitFull(Recorder recorder)
    {
        var limit = recorder.Clock.Elapsed + TimeSpan.FromSeconds(5);
        while (!recorder.Next().HasFlag(RepositoryChangeKind.Full))
            Assert.True(recorder.Clock.Elapsed < limit, "no Full report after a write");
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
                    recorder.Clock.Advance(TimeSpan.FromMilliseconds(1));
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

        recorder.Clock.Advance(TimeSpan.FromMilliseconds(100));
        Assert.Empty(recorder.Reports);
    }

    [Fact]
    public void A_suppression_observes_what_it_hears()
    {
        using var recorder = new Recorder(TimeSpan.FromMilliseconds(50));
        var suppression = recorder.Debouncer.Suppress();

        recorder.Debouncer.Add(RepositoryChangeKind.Index);
        recorder.Debouncer.Observe(RepositoryChangeKind.WorkingTree);
        suppression.Dispose();

        Assert.Equal(RepositoryChangeKind.Index | RepositoryChangeKind.WorkingTree, suppression.Observed);
    }

    [Fact]
    public void Without_the_post_write_full_nothing_is_reported_and_late_echoes_drop()
    {
        var debounce = TimeSpan.FromMilliseconds(10);
        using var recorder = new Recorder(debounce, reportFullAfterWrite: false);
        var suppression = recorder.Debouncer.Suppress();
        recorder.Debouncer.Add(RepositoryChangeKind.Refs);
        suppression.Dispose();

        recorder.AssertQuiet(debounce * 10);
        recorder.Debouncer.Add(RepositoryChangeKind.Refs);
        recorder.AssertQuiet(debounce * 2);
        recorder.Debouncer.Add(RepositoryChangeKind.Refs | RepositoryChangeKind.Objects);
        Assert.Equal(RepositoryChangeKind.Refs | RepositoryChangeKind.Objects, recorder.Next());
        recorder.Clock.Advance(TimeSpan.FromMilliseconds(300) - recorder.Clock.Elapsed);
        recorder.Debouncer.Add(RepositoryChangeKind.Refs);

        Assert.Equal(RepositoryChangeKind.Refs, recorder.Next());
    }

    [Fact]
    public void Pending_kinds_move_into_the_suppression_but_not_into_the_echo_set()
    {
        var debounce = TimeSpan.FromMilliseconds(50);
        using var recorder = new Recorder(debounce, reportFullAfterWrite: false);
        recorder.Debouncer.Add(RepositoryChangeKind.WorkingTree);

        var suppression = recorder.Debouncer.Suppress();
        Assert.Equal(RepositoryChangeKind.WorkingTree, suppression.Observed);
        suppression.Dispose();
        recorder.AssertQuiet(TimeSpan.FromMilliseconds(100));
        recorder.Debouncer.Add(RepositoryChangeKind.WorkingTree);

        Assert.Equal(RepositoryChangeKind.WorkingTree, recorder.Next());
    }

    [Fact]
    public void Overlapping_suppressions_each_observe_their_own_span()
    {
        using var recorder = new Recorder(TimeSpan.FromMilliseconds(50), reportFullAfterWrite: false);
        var a = recorder.Debouncer.Suppress();
        recorder.Debouncer.Add(RepositoryChangeKind.Index);
        var b = recorder.Debouncer.Suppress();
        recorder.Debouncer.Add(RepositoryChangeKind.Refs);
        a.Dispose();
        recorder.Debouncer.Add(RepositoryChangeKind.Head);
        b.Dispose();

        Assert.Equal(RepositoryChangeKind.Index | RepositoryChangeKind.Refs, a.Observed);
        Assert.Equal(RepositoryChangeKind.Refs | RepositoryChangeKind.Head, b.Observed);
    }

    // A fetch writes no work-tree file: a work-tree edit heard while it is held is observed, but an outside work-tree
    // edit just after it is no echo of it.
    [Fact]
    public void A_kind_the_write_cannot_echo_is_observed_but_reported_inside_the_grace_window()
    {
        using var recorder = new Recorder(TimeSpan.FromMilliseconds(50), LongGrace, reportFullAfterWrite: false);
        var suppression = recorder.Debouncer.Suppress(~RepositoryChangeKind.WorkingTree);
        recorder.Debouncer.Add(RepositoryChangeKind.Refs | RepositoryChangeKind.WorkingTree);
        suppression.Dispose();
        recorder.AssertQuiet(TimeSpan.FromMilliseconds(100));

        recorder.Debouncer.Add(RepositoryChangeKind.Refs);
        recorder.Debouncer.Add(RepositoryChangeKind.WorkingTree);

        Assert.Equal(RepositoryChangeKind.Refs | RepositoryChangeKind.WorkingTree, suppression.Observed);
        Assert.Equal(RepositoryChangeKind.WorkingTree, recorder.Next());
    }

    [Fact]
    public void A_write_that_can_echo_every_kind_drops_a_work_tree_notice_inside_the_grace_window()
    {
        using var recorder = new Recorder(TimeSpan.FromMilliseconds(50), LongGrace, reportFullAfterWrite: false);
        var suppression = recorder.Debouncer.Suppress();
        recorder.Debouncer.Add(RepositoryChangeKind.WorkingTree);
        suppression.Dispose();

        recorder.Debouncer.Add(RepositoryChangeKind.WorkingTree);

        Assert.Equal(RepositoryChangeKind.WorkingTree, suppression.Observed);
        recorder.AssertQuiet(TimeSpan.FromMilliseconds(300));
    }

    [Fact]
    public void Overlapping_suppressions_echo_the_union_of_their_kinds()
    {
        using var recorder = new Recorder(TimeSpan.FromMilliseconds(50), LongGrace, reportFullAfterWrite: false);
        var fetch = recorder.Debouncer.Suppress(~RepositoryChangeKind.WorkingTree);
        var checkout = recorder.Debouncer.Suppress();
        recorder.Debouncer.Add(RepositoryChangeKind.WorkingTree);
        checkout.Dispose();
        fetch.Dispose();

        recorder.Debouncer.Add(RepositoryChangeKind.WorkingTree);

        Assert.Equal(RepositoryChangeKind.WorkingTree, fetch.Observed);
        recorder.AssertQuiet(TimeSpan.FromMilliseconds(300));
    }
}
