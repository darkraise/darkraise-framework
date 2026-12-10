using System.Collections.Concurrent;
using System.Diagnostics;
using Darkraise.Git.Layout;
using Darkraise.Git.Watching;

namespace Darkraise.Tests.Git;

public sealed class RepositoryWatcherClockTests : IDisposable
{
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(50);

    private readonly GitTestEnvironment _environment = new();
    private readonly ManualClock _clock = new();
    private readonly ConcurrentQueue<(TimeSpan At, RepositoryChangeKind Kinds)> _reports = new();
    private readonly List<RepositoryWatcher> _watchers = [];

    [Fact]
    public void Overflow_reports_are_spaced_by_a_doubling_gap()
    {
        var watcher = StartWatcher(out var workTree);

        RunDoublingSchedule(watcher, workTree);

        var times = _reports.Select(report => report.At).ToArray();
        Assert.Equal(7, times.Length);
        Assert.All(_reports, report => Assert.Equal(RepositoryChangeKind.WorkingTree, report.Kinds));
        var minimums = new[] { 3, 6, 12, 24, 30, 30 };
        for (var i = 0; i < minimums.Length; i++)
            Assert.True(times[i + 1] - times[i] >= TimeSpan.FromSeconds(minimums[i]), $"gap {i}: {times[i + 1] - times[i]}");
    }

    [Fact]
    public void A_minute_without_overflow_resets_the_gap()
    {
        var watcher = StartWatcher(out var workTree);

        watcher.OverflowForTest(workTree);
        _clock.Advance(TimeSpan.FromSeconds(1));
        watcher.OverflowForTest(workTree);
        _clock.Advance(TimeSpan.FromSeconds(2));
        _clock.Advance(TimeSpan.FromSeconds(61));
        watcher.OverflowForTest(workTree);
        _clock.Advance(TimeSpan.FromSeconds(1));
        watcher.OverflowForTest(workTree);
        _clock.Advance(TimeSpan.FromSeconds(10));

        var times = _reports.Select(report => report.At).ToArray();
        Assert.Equal(4, times.Length);
        var last = times[3] - times[2];
        Assert.True(last >= TimeSpan.FromSeconds(3) && last <= TimeSpan.FromSeconds(3) + Debounce, last.ToString());
    }

    [Fact]
    public void An_overflow_before_a_late_gap_end_stays_in_that_gap()
    {
        var late = new LateClock(_clock);
        var workTree = _environment.CreateDirectory("work");
        var gitDir = _environment.CreateDirectory(Path.Combine("work", ".git"));
        var layout = new RepositoryLayout(workTree, gitDir, gitDir, false, false, false, ObjectFormat.Sha1, RefStorage.Files);
        var watcher = new RepositoryWatcher(layout, new RepositoryWatcherOptions { Debounce = Debounce }, false, late);
        _watchers.Add(watcher);
        watcher.Changed += (_, e) => _reports.Enqueue((_clock.Elapsed, e.Kinds));
        watcher.Start();

        watcher.OverflowForTest(workTree);
        late.Advance(TimeSpan.FromSeconds(1));
        late.AdvanceWithoutRunning(TimeSpan.FromSeconds(2.05));
        // The gap ended at 3 s, but its callback has not run yet: this overflow is held, and the callback releases it.
        watcher.OverflowForTest(workTree);
        late.RunLate();
        late.Advance(TimeSpan.FromSeconds(0.5));
        // The released report opened a 6 s gap, which holds this one until 9.05 s.
        watcher.OverflowForTest(workTree);
        for (var second = 0; second < 30; second++)
            late.Advance(TimeSpan.FromSeconds(1));

        var times = _reports.Select(report => report.At).ToArray();
        Assert.Equal(3, times.Length);
        Assert.True(times[2] >= TimeSpan.FromSeconds(9.05), times[2].ToString());
    }

    [Fact]
    public void Ordinary_events_do_not_wait_on_the_back_off()
    {
        var watcher = StartWatcher(out var workTree);
        watcher.OverflowForTest(workTree);
        _clock.Advance(TimeSpan.FromSeconds(1));
        watcher.OverflowForTest(workTree);

        watcher.NotifyForTest(Path.Combine(workTree, ".git", "refs", "heads", "x"));
        _clock.Advance(Debounce);

        Assert.Equal(
            new[] { RepositoryChangeKind.WorkingTree, RepositoryChangeKind.Refs },
            _reports.Select(report => report.Kinds)
        );
        Assert.Equal(TimeSpan.FromSeconds(1) + Debounce, _reports.Last().At);
    }

    [Fact]
    public void The_back_off_traces_its_hold_and_release_at_most_every_ten_seconds()
    {
        var listener = new ClockTraceListener(_clock);
        Trace.Listeners.Add(listener);
        try
        {
            var watcher = StartWatcher(out var workTree);

            RunDoublingSchedule(watcher, workTree);

            var lines = listener.Lines.Where(line => line.Text.Contains(_environment.Root, StringComparison.Ordinal)).ToArray();
            foreach (var kind in new[] { "overflow back-off: holding for", "overflow back-off: released after" })
            {
                var times = lines
                    .Where(line => line.Text.Contains(kind, StringComparison.Ordinal))
                    .Select(line => line.At)
                    .ToArray();
                Assert.True(times.Length >= 2, $"{kind}: {times.Length} lines");
                for (var i = 1; i < times.Length; i++)
                    Assert.True(times[i] - times[i - 1] >= TimeSpan.FromSeconds(10), $"{kind}: {times[i - 1]} then {times[i]}");
            }
            Assert.All(lines, line => Assert.StartsWith("RepositoryWatcher: ", line.Text, StringComparison.Ordinal));
        }
        finally
        {
            Trace.Listeners.Remove(listener);
        }
    }

    [Fact]
    public async Task A_failed_restart_traces_its_fall_back_to_polling()
    {
        var listener = new ClockTraceListener(_clock);
        Trace.Listeners.Add(listener);
        try
        {
            var watcher = StartWatcher(out _);
            var gitRoot = watcher.Roots.Single(root => root.Kind == WatchRootKind.Git).Path;
            watcher.FailRestartForTest(new IOException("no more watches"));

            watcher.TerminalErrorForTest(gitRoot);
            await WaitUntilAsync(() => Lines(listener, "fell back to polling").Length > 0);

            var line = Assert.Single(Lines(listener, "fell back to polling"));
            Assert.Contains($"root {gitRoot} fell back to polling: no more watches", line, StringComparison.Ordinal);
        }
        finally
        {
            Trace.Listeners.Remove(listener);
        }
    }

    [Fact]
    public void A_failed_start_is_traced_and_still_throws()
    {
        var listener = new ClockTraceListener(_clock);
        Trace.Listeners.Add(listener);
        try
        {
            var workTree = _environment.CreateDirectory("work");
            var gitDir = Path.Combine(_environment.Root, "elsewhere", "git");
            var layout = new RepositoryLayout(workTree, gitDir, gitDir, false, false, true, ObjectFormat.Sha1, RefStorage.Files);
            var watcher = new RepositoryWatcher(layout, new RepositoryWatcherOptions { Debounce = Debounce }, false, _clock);
            _watchers.Add(watcher);

            Assert.ThrowsAny<ArgumentException>(watcher.Start);

            var line = Assert.Single(Lines(listener, "could not be watched"));
            Assert.Contains($"root {gitDir} could not be watched: ", line, StringComparison.Ordinal);
        }
        finally
        {
            Trace.Listeners.Remove(listener);
        }
    }

    [Fact]
    public async Task A_paused_poller_captures_nothing_and_polls_at_once_when_resumed()
    {
        var (watcher, repository) = await StartPollingAsync();
        var afterStart = watcher.SnapshotsForTest;

        watcher.PollingPaused = true;
        await _environment.GitAsync(repository, "branch", "while-paused");
        for (var interval = 0; interval < 5; interval++)
            _clock.Advance(PollingInterval);

        Assert.Empty(_reports);
        Assert.Equal(afterStart, watcher.SnapshotsForTest);

        watcher.PollingPaused = false;
        _clock.Advance(TimeSpan.Zero);
        Assert.Equal(afterStart + 1, watcher.SnapshotsForTest);
        _clock.Advance(Debounce);

        var report = Assert.Single(_reports);
        Assert.True(report.Kinds.HasFlag(RepositoryChangeKind.Refs), report.Kinds.ToString());
    }

    [Fact]
    public async Task Resuming_reads_nothing_on_the_calling_thread()
    {
        var (watcher, _) = await StartPollingAsync();
        var captures = new ConcurrentQueue<int>();
        watcher.CaptureHookForTest = () => captures.Enqueue(Environment.CurrentManagedThreadId);

        watcher.PollingPaused = true;
        watcher.PollingPaused = false;
        Assert.Empty(captures);

        var timerThread = new Thread(() => _clock.Advance(TimeSpan.Zero));
        timerThread.Start();
        timerThread.Join();

        Assert.Equal(new[] { timerThread.ManagedThreadId }, captures);
    }

    private static readonly TimeSpan PollingInterval = TimeSpan.FromSeconds(5);

    private async Task<(RepositoryWatcher Watcher, string Repository)> StartPollingAsync()
    {
        var repository = await _environment.InitRepositoryAsync("polled");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first");
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);
        var watcher = new RepositoryWatcher(
            open.Layout,
            new RepositoryWatcherOptions { Debounce = Debounce, PollingInterval = PollingInterval },
            forcePolling: true,
            _clock
        );
        _watchers.Add(watcher);
        watcher.Changed += (_, e) => _reports.Enqueue((_clock.Elapsed, e.Kinds));
        watcher.Start();
        return (watcher, repository);
    }

    // Overflows the work-tree root at 0 s, then 1 s into each following gap, six times, and lets every held report out.
    private void RunDoublingSchedule(RepositoryWatcher watcher, string workTree)
    {
        watcher.OverflowForTest(workTree);
        for (var held = 1; held <= 6; held++)
        {
            _clock.Advance(TimeSpan.FromSeconds(1));
            watcher.OverflowForTest(workTree);
            var deadline = _clock.Elapsed + TimeSpan.FromSeconds(60);
            while (_reports.Count <= held && _clock.Elapsed < deadline)
                _clock.Advance(Step);
        }
        _clock.Advance(TimeSpan.FromSeconds(200) - _clock.Elapsed);
    }

    private string[] Lines(ClockTraceListener listener, string text) =>
        [
            .. listener
                .Lines.Select(line => line.Text)
                .Where(line =>
                    line.Contains(_environment.Root, StringComparison.Ordinal) && line.Contains(text, StringComparison.Ordinal)
                ),
        ];

    private RepositoryWatcher StartWatcher(out string workTree)
    {
        workTree = _environment.CreateDirectory("work");
        var gitDir = _environment.CreateDirectory(Path.Combine("work", ".git"));
        var layout = new RepositoryLayout(workTree, gitDir, gitDir, false, false, false, ObjectFormat.Sha1, RefStorage.Files);
        var watcher = new RepositoryWatcher(layout, new RepositoryWatcherOptions { Debounce = Debounce }, false, _clock);
        _watchers.Add(watcher);
        watcher.Changed += (_, e) => _reports.Enqueue((_clock.Elapsed, e.Kinds));
        watcher.Start();
        return watcher;
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var clock = Stopwatch.StartNew();
        while (!condition() && clock.Elapsed < TimeSpan.FromSeconds(5))
            await Task.Delay(20);
    }

    public void Dispose()
    {
        foreach (var watcher in _watchers)
            watcher.Dispose();
        _environment.Dispose();
    }

    // A real timer's callback runs some time after it falls due: this clock queues every callback until RunLate.
    private sealed class LateClock(ManualClock inner) : TimeProvider
    {
        private readonly ConcurrentQueue<Action> _late = new();

        public override long TimestampFrequency => inner.TimestampFrequency;

        public override long GetTimestamp() => inner.GetTimestamp();

        public override DateTimeOffset GetUtcNow() => inner.GetUtcNow();

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            inner.CreateTimer(_ => _late.Enqueue(() => callback(state)), null, dueTime, period);

        public void Advance(TimeSpan duration)
        {
            inner.Advance(duration);
            RunLate();
        }

        public void AdvanceWithoutRunning(TimeSpan duration) => inner.Advance(duration);

        public void RunLate()
        {
            while (_late.TryDequeue(out var callback))
                callback();
        }
    }

    // Stamps each line with the fake time it was written at; Trace.Listeners is process-global, so tests filter by path.
    private sealed class ClockTraceListener(ManualClock clock) : TraceListener
    {
        public ConcurrentQueue<(TimeSpan At, string Text)> Lines { get; } = new();

        public override void Write(string? message) { }

        public override void WriteLine(string? message)
        {
            if (message is not null)
                Lines.Enqueue((clock.Elapsed, message));
        }

        public override void TraceEvent(
            TraceEventCache? eventCache,
            string source,
            TraceEventType eventType,
            int id,
            string? message
        )
        {
            if (message is not null)
                Lines.Enqueue((clock.Elapsed, message));
        }
    }
}
