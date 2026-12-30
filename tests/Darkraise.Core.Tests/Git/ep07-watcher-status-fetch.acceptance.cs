using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Listing;
using Darkraise.Git.Status;
using Darkraise.Git.Watching;

namespace Darkraise.Tests.Git;

// Acceptance tests of the EP-07 watcher, status and background fetch design (the framework half, EP-07a), written
// from the spec's acceptance text. A statement that also describes Sourced is tested only as far as the framework's
// watcher, ignore filter, status, listing and write-suppression APIs must go for it to hold.

internal static class Ep07Support
{
    internal static string Key(string path)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        return OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? full.ToUpperInvariant() : full;
    }

    internal static async Task<RepositoryLayout> OpenAsync(GitTestEnvironment environment, string path)
    {
        var open = await RepositoryLocator.OpenAsync(environment.Runner, path);
        Assert.True(open.Success, open.Message);
        return open.Layout;
    }

    internal static async Task<bool> WaitAsync(Func<bool> condition, TimeSpan timeout)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.Elapsed > timeout)
                return false;
            await Task.Delay(10);
        }
        return true;
    }

    // Files spread over directories under root; the directories are created first.
    internal static void WriteFiles(string root, int count, string prefix, int directories = 20)
    {
        for (var d = 0; d < directories; d++)
            Directory.CreateDirectory(Path.Combine(root, $"d{d}"));
        Parallel.For(0, count, i => File.WriteAllText(Path.Combine(root, $"d{i % directories}", $"{prefix}{i}.txt"), "x"));
    }

    internal static RepositoryWatcher NewWatcher(
        RepositoryLayout layout,
        RepositoryWatcherOptions options,
        TimeProvider clock,
        bool forcePolling = false
    ) => new(layout, options, forcePolling, clock);

    internal static string WorkTreeRoot(RepositoryWatcher watcher) =>
        watcher.Roots.Single(root => root.Kind == WatchRootKind.WorkTree).Path;

    internal static string GitRoot(RepositoryWatcher watcher) =>
        watcher.Roots.Single(root => root.Kind == WatchRootKind.Git).Path;

    internal static Func<IReadOnlyList<string>, CancellationToken, Task<IReadOnlyList<bool>>> Droppable(bool verdict) =>
        (paths, _) => Task.FromResult<IReadOnlyList<bool>>([.. paths.Select(_ => verdict)]);
}

// What a watcher reported, with the time of each report.
internal sealed class Ep07Log
{
    private readonly ConcurrentQueue<(TimeSpan At, RepositoryChangeKind Kinds)> _reports = new();

    internal Ep07Log(RepositoryWatcher watcher, Func<TimeSpan> now) =>
        watcher.Changed += (_, e) => _reports.Enqueue((now(), e.Kinds));

    internal (TimeSpan At, RepositoryChangeKind Kinds)[] Reports => [.. _reports];

    internal RepositoryChangeKind[] Kinds => [.. _reports.Select(report => report.Kinds)];

    internal RepositoryChangeKind Union
    {
        get
        {
            var union = RepositoryChangeKind.None;
            foreach (var report in _reports)
                union |= report.Kinds;
            return union;
        }
    }

    internal bool Has(RepositoryChangeKind kind) => (Union & kind) == kind;

    internal string Describe() => string.Join(", ", _reports.Select(report => $"{report.Kinds}@{report.At.TotalSeconds:F2}s"));

    internal void Clear()
    {
        while (_reports.TryDequeue(out _)) { }
    }
}

// A watcher on the real clock, with its log.
internal sealed class Ep07Probe : IDisposable
{
    private readonly Stopwatch _elapsed = Stopwatch.StartNew();

    private Ep07Probe(RepositoryWatcher watcher)
    {
        Watcher = watcher;
        Log = new Ep07Log(watcher, () => _elapsed.Elapsed);
    }

    internal RepositoryWatcher Watcher { get; }

    internal Ep07Log Log { get; }

    internal TimeSpan Elapsed => _elapsed.Elapsed;

    internal static async Task<Ep07Probe> StartAsync(RepositoryLayout layout, RepositoryWatcherOptions options)
    {
        var probe = new Ep07Probe(new RepositoryWatcher(layout, options));
        probe.Watcher.Start();
        // A FileSystemWatcher hears nothing that happened before it was running.
        await Task.Delay(300);
        return probe;
    }

    public void Dispose() => Watcher.Dispose();
}

internal sealed class Ep07TraceListener(Func<TimeSpan> now) : TraceListener
{
    private readonly ConcurrentQueue<(TimeSpan At, string Text)> _lines = new();

    internal (TimeSpan At, string Text)[] Lines => [.. _lines];

    public override void Write(string? message) { }

    public override void WriteLine(string? message) { }

    public override void TraceEvent(TraceEventCache? eventCache, string source, TraceEventType eventType, int id, string? message)
    {
        if (eventType == TraceEventType.Warning)
            _lines.Enqueue((now(), message ?? ""));
    }

    public override void TraceEvent(
        TraceEventCache? eventCache,
        string source,
        TraceEventType eventType,
        int id,
        string? format,
        params object?[]? args
    )
    {
        if (eventType == TraceEventType.Warning)
            _lines.Enqueue(
                (
                    now(),
                    args is null || args.Length == 0
                        ? format ?? ""
                        : string.Format(CultureInfo.InvariantCulture, format ?? "", args)
                )
            );
    }
}

// A1, A2, A3, A41: roots, overflow kinds, the back-off, and overflow during a write.
public sealed class Ep07RootsAndOverflowAcceptanceTests : IDisposable
{
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(100);

    private readonly GitTestEnvironment _environment = new();
    private readonly ManualClock _clock = new();
    private readonly List<RepositoryWatcher> _watchers = [];

    public void Dispose()
    {
        foreach (var watcher in _watchers)
            watcher.Dispose();
        _environment.Dispose();
    }

    private async Task<RepositoryLayout> RepositoryAsync(string name)
    {
        var path = await _environment.InitRepositoryAsync(name, "-b", "main");
        await _environment.CommitFileAsync(path, "a.txt", "a", "first");
        return await Ep07Support.OpenAsync(_environment, path);
    }

    private (RepositoryWatcher Watcher, Ep07Log Log) Watch(RepositoryLayout layout, RepositoryWatcherOptions? options = null)
    {
        var watcher = Ep07Support.NewWatcher(layout, options ?? new RepositoryWatcherOptions { Debounce = Debounce }, _clock);
        _watchers.Add(watcher);
        var log = new Ep07Log(watcher, () => _clock.Elapsed);
        watcher.Start();
        return (watcher, log);
    }

    private static void AssertRoots(RepositoryWatcher watcher, params (string Path, WatchRootKind Kind)[] expected)
    {
        var actual = watcher.Roots.Select(root => (Ep07Support.Key(root.Path), root.Kind)).OrderBy(item => item.Item1).ToArray();
        var wanted = expected.Select(root => (Ep07Support.Key(root.Path), root.Kind)).OrderBy(item => item.Item1).ToArray();
        Assert.Equal(wanted, actual);
        // One FileSystemWatcher per root.
        var watching = watcher.WatchersForTest.Select(item => Ep07Support.Key(item.Path)).OrderBy(path => path).ToArray();
        Assert.Equal(wanted.Select(root => root.Item1).OrderBy(path => path).ToArray(), watching);
    }

    private async Task AdvanceUntilAsync(Func<bool> condition, TimeSpan step, int maxSteps = 200)
    {
        for (var i = 0; i < maxSteps && !condition(); i++)
        {
            _clock.Advance(step);
            await Task.Delay(5);
        }
    }

    [Fact]
    public async Task a1_ordinary_linked_submodule_and_bare_roots()
    {
        // An ordinary repository: the work tree and .git.
        var ordinary = await RepositoryAsync("ordinary");
        var (ordinaryWatcher, _) = Watch(ordinary);
        AssertRoots(
            ordinaryWatcher,
            (ordinary.WorkTree!, WatchRootKind.WorkTree),
            (Path.Combine(ordinary.WorkTree!, ".git"), WatchRootKind.Git)
        );

        // A linked worktree: its own work tree and the common dir.
        var linkedPath = Path.Combine(_environment.Root, "linked");
        await _environment.GitAsync(ordinary.WorkTree!, "worktree", "add", "-q", "-b", "linked-branch", linkedPath);
        var linked = await Ep07Support.OpenAsync(_environment, linkedPath);
        Assert.True(linked.IsLinkedWorktree);
        var (linkedWatcher, _) = Watch(linked);
        AssertRoots(
            linkedWatcher,
            (linkedPath, WatchRootKind.WorkTree),
            (Path.Combine(ordinary.WorkTree!, ".git"), WatchRootKind.Git)
        );

        // A submodule: its work tree and its git dir under the superproject's .git/modules.
        var source = await _environment.InitRepositoryAsync("submodule-source", "-b", "main");
        await _environment.CommitFileAsync(source, "lib.txt", "lib", "lib");
        var super = await _environment.InitRepositoryAsync("super", "-b", "main");
        await _environment.CommitFileAsync(super, "s.txt", "s", "super");
        await _environment.GitAsync(super, "-c", "protocol.file.allow=always", "submodule", "add", "-q", source, "sub");
        var submodule = await Ep07Support.OpenAsync(_environment, Path.Combine(super, "sub"));
        Assert.True(submodule.IsSubmodule);
        var (submoduleWatcher, _) = Watch(submodule);
        AssertRoots(
            submoduleWatcher,
            (Path.Combine(super, "sub"), WatchRootKind.WorkTree),
            (Path.Combine(super, ".git", "modules", "sub"), WatchRootKind.Git)
        );

        // A bare repository: its git dir only.
        var barePath = await _environment.InitRepositoryAsync("bare.git", "--bare");
        var bare = await Ep07Support.OpenAsync(_environment, barePath);
        Assert.True(bare.IsBare);
        var (bareWatcher, _) = Watch(bare);
        AssertRoots(bareWatcher, (barePath, WatchRootKind.Git));
    }

    [Fact]
    public async Task a2_overflow_is_working_tree_on_the_work_tree_root_and_full_on_the_git_root()
    {
        var layout = await RepositoryAsync("a2");

        var (workTreeWatcher, workTreeLog) = Watch(layout);
        workTreeWatcher.OverflowForTest(Ep07Support.WorkTreeRoot(workTreeWatcher));
        await AdvanceUntilAsync(() => workTreeLog.Reports.Length > 0, Debounce);
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal([RepositoryChangeKind.WorkingTree], workTreeLog.Kinds);

        var (gitWatcher, gitLog) = Watch(layout);
        gitWatcher.OverflowForTest(Ep07Support.GitRoot(gitWatcher));
        await AdvanceUntilAsync(() => gitLog.Reports.Length > 0, Debounce);
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal([RepositoryChangeKind.Full], gitLog.Kinds);
    }

    [Fact]
    public async Task a3_work_tree_overflow_reports_back_off_3_6_12_24_then_30_seconds_and_reset_after_60()
    {
        var layout = await RepositoryAsync("a3");
        var (watcher, log) = Watch(layout);
        var workTree = Ep07Support.WorkTreeRoot(watcher);

        TimeSpan lastOverflow = default;
        for (var second = 0; second < 200; second++)
        {
            watcher.OverflowForTest(workTree);
            lastOverflow = _clock.Elapsed;
            _clock.Advance(TimeSpan.FromSeconds(1));
        }
        // Whatever is still held is released within the longest gap.
        _clock.Advance(TimeSpan.FromSeconds(60));

        var times = log.Reports.Select(report => report.At).ToArray();
        Assert.All(log.Reports, report => Assert.Equal(RepositoryChangeKind.WorkingTree, report.Kinds));
        Assert.True(times.Length >= 7, $"reports: {log.Describe()}");
        for (var i = 0; i + 1 < times.Length; i++)
        {
            var minimum = TimeSpan.FromSeconds(Math.Min(3 * Math.Pow(2, i), 30));
            Assert.True(times[i + 1] - times[i] >= minimum, $"gap {i}: {times[i + 1] - times[i]} is under {minimum}");
        }
        Assert.True(times[^1] >= lastOverflow, $"the last held report was never released: {log.Describe()}");

        // More than 60 s have passed since the last overflow, so the gap is back to 3 s.
        _clock.Advance(TimeSpan.FromSeconds(61));
        var before = log.Reports.Length;
        watcher.OverflowForTest(workTree);
        _clock.Advance(TimeSpan.FromSeconds(1));
        watcher.OverflowForTest(workTree);
        _clock.Advance(TimeSpan.FromSeconds(20));
        var after = log.Reports.Skip(before).Select(report => report.At).ToArray();
        Assert.Equal(2, after.Length);
        var reset = after[1] - after[0];
        Assert.True(reset >= TimeSpan.FromSeconds(3) && reset < TimeSpan.FromSeconds(6), $"after the reset the gap was {reset}");
    }

    [Fact]
    public async Task a41_overflow_during_a_write_is_observed_by_the_root_it_came_from()
    {
        var layout = await RepositoryAsync("a41");
        var options = new RepositoryWatcherOptions { Debounce = Debounce, ReportFullAfterWrite = false };

        // The work-tree root: WorkingTree, and not Full.
        var (watcher, _) = Watch(layout, options);
        var write = watcher.SuppressDuringWrite();
        watcher.OverflowForTest(Ep07Support.WorkTreeRoot(watcher));
        Assert.True(write.Observed.HasFlag(RepositoryChangeKind.WorkingTree), $"observed {write.Observed}");
        Assert.False(write.Observed.HasFlag(RepositoryChangeKind.Full), $"observed {write.Observed}");
        write.Dispose();
        Assert.True(write.Observed.HasFlag(RepositoryChangeKind.WorkingTree), $"final {write.Observed}");

        // A Git root: Full.
        var second = watcher.SuppressDuringWrite();
        watcher.OverflowForTest(Ep07Support.GitRoot(watcher));
        Assert.True(second.Observed.HasFlag(RepositoryChangeKind.Full), $"observed {second.Observed}");
        second.Dispose();
        Assert.True(second.Observed.HasFlag(RepositoryChangeKind.Full), $"final {second.Observed}");

        // An overflow the back-off holds is still recorded when it happens.
        var (held, _) = Watch(layout, options);
        var root = Ep07Support.WorkTreeRoot(held);
        held.OverflowForTest(root);
        _clock.Advance(TimeSpan.FromSeconds(1));
        using var inGap = held.SuppressDuringWrite();
        held.OverflowForTest(root);
        Assert.True(inGap.Observed.HasFlag(RepositoryChangeKind.WorkingTree), $"observed {inGap.Observed}");
    }
}

// A9, A48: what the real work-tree and git roots report.
[Trait("Category", "Timing")]
public sealed class Ep07RealWatcherAcceptanceTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    public void Dispose() => _environment.Dispose();

    private async Task<(string Path, RepositoryLayout Layout)> RepositoryAsync(string name)
    {
        var path = await _environment.InitRepositoryAsync(name, "-b", "main");
        await _environment.CommitFileAsync(path, "a.txt", "a", "first");
        await _environment.CommitFileAsync(path, "b.txt", "b", "second");
        return (path, await Ep07Support.OpenAsync(_environment, path));
    }

    [Fact]
    public async Task a9_a_path_under_dot_git_is_reported_once_by_the_git_root_and_never_classified_by_the_work_tree_root()
    {
        var (repository, layout) = await RepositoryAsync("a9");
        var sha = await _environment.GitAsync(repository, "rev-parse", "HEAD");
        using var probe = await Ep07Probe.StartAsync(
            layout,
            new RepositoryWatcherOptions { Debounce = TimeSpan.FromMilliseconds(100) }
        );

        File.WriteAllText(Path.Combine(layout.GitDir, "refs", "heads", "feature"), sha + "\n");
        Assert.True(await Ep07Support.WaitAsync(() => probe.Log.Reports.Length > 0, TimeSpan.FromSeconds(5)), "no report");
        await Task.Delay(1000);

        Assert.Single(probe.Log.Reports);
        Assert.Equal(RepositoryChangeKind.Refs, probe.Log.Union);
        // The work-tree root did see the path (so the test is meaningful) and did not classify it.
        Assert.True(probe.Watcher.WorkTreeGitPathsDroppedForTest > 0, "the work-tree root never saw the path");
        Assert.Equal(0, probe.Watcher.WorkTreeGitPathsClassifiedForTest);
    }

    [Fact]
    public async Task a48_an_edit_before_a_write_and_an_edit_after_it_are_both_heard()
    {
        var (repository, layout) = await RepositoryAsync("a48");
        var sha = await _environment.GitAsync(repository, "rev-parse", "HEAD");
        using var probe = await Ep07Probe.StartAsync(
            layout,
            new RepositoryWatcherOptions { Debounce = TimeSpan.FromMilliseconds(300), ReportFullAfterWrite = false }
        );

        // An outside edit 100 ms before the write starts.
        File.AppendAllText(Path.Combine(repository, "a.txt"), "outside 1");
        await Task.Delay(100);
        var write = probe.Watcher.SuppressDuringWrite();
        var refFile = Path.Combine(layout.GitDir, "refs", "remotes", "origin", "main");
        Directory.CreateDirectory(Path.GetDirectoryName(refFile)!);
        File.WriteAllText(refFile, sha + "\n");
        await Task.Delay(200);
        write.Dispose();
        var writeEnded = probe.Elapsed;

        // Either the write carries the edit in Observed, or the watcher reports it, within 2 s of the write.
        var carried = write.Observed.HasFlag(RepositoryChangeKind.WorkingTree);
        var reported =
            carried
            || await Ep07Support.WaitAsync(() => probe.Log.Has(RepositoryChangeKind.WorkingTree), TimeSpan.FromSeconds(2));
        Assert.True(reported, $"the first edit reached neither Observed ({write.Observed}) nor Changed ({probe.Log.Describe()})");

        // A second outside edit 100 ms after the write ended is reported as WorkingTree.
        await Task.Delay(Math.Max(0, 100 - (int)(probe.Elapsed - writeEnded).TotalMilliseconds));
        var secondEdit = probe.Elapsed;
        File.AppendAllText(Path.Combine(repository, "b.txt"), "outside 2");
        var heard = await Ep07Support.WaitAsync(
            () =>
                probe.Log.Reports.Any(report => report.At > secondEdit && report.Kinds.HasFlag(RepositoryChangeKind.WorkingTree)),
            TimeSpan.FromSeconds(2)
        );
        Assert.True(heard, $"the second edit was not reported: {probe.Log.Describe()}");
    }
}

// A13, A14: what a write's suppression and the watcher say, for a polling or failed watcher and for the post-write Full.
public sealed class Ep07WriteSuppressionAcceptanceTests : IDisposable
{
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(100);

    private readonly GitTestEnvironment _environment = new();
    private readonly ManualClock _clock = new();
    private readonly List<RepositoryWatcher> _watchers = [];

    public void Dispose()
    {
        foreach (var watcher in _watchers)
            watcher.Dispose();
        _environment.Dispose();
    }

    private async Task<(string Path, RepositoryLayout Layout, string Sha)> RepositoryAsync(string name)
    {
        var path = await _environment.InitRepositoryAsync(name, "-b", "main");
        var sha = await _environment.CommitFileAsync(path, "a.txt", "a", "first");
        return (path, await Ep07Support.OpenAsync(_environment, path), sha);
    }

    private (RepositoryWatcher Watcher, Ep07Log Log) Watch(
        RepositoryLayout layout,
        RepositoryWatcherOptions options,
        bool forcePolling = false
    )
    {
        var watcher = Ep07Support.NewWatcher(layout, options, _clock, forcePolling);
        _watchers.Add(watcher);
        var log = new Ep07Log(watcher, () => _clock.Elapsed);
        watcher.Start();
        return (watcher, log);
    }

    private static RepositoryWatcherOptions Options(bool reportFull = false) =>
        new()
        {
            Debounce = Debounce,
            ReportFullAfterWrite = reportFull,
            // No poll tick can fall inside a test.
            PollingInterval = TimeSpan.FromHours(1),
        };

    private async Task AssertQuietWriteAsync(
        RepositoryWatcher watcher,
        Ep07Log log,
        string repository,
        string sha,
        string description,
        RepositoryChangeKind mayObserve
    )
    {
        var refFile = Path.Combine(repository, ".git", "refs", "remotes", "origin", "main");
        Directory.CreateDirectory(Path.GetDirectoryName(refFile)!);
        log.Clear();
        var write = watcher.SuppressDuringWrite();
        File.WriteAllText(refFile, sha + "\n");
        await Task.Delay(50);
        Assert.False(write.IsWorkTreeObserved, $"{description}: the work tree is not observed during the write");
        // A Git root that still runs hears the ref write; nothing may be heard of the work tree.
        Assert.Equal(RepositoryChangeKind.None, write.Observed & ~mayObserve);
        write.Dispose();
        Assert.False(write.IsWorkTreeObserved, $"{description}: the work tree is not observed after the write");
        Assert.Equal(RepositoryChangeKind.None, write.Observed & ~mayObserve);
        _clock.Advance(TimeSpan.FromMilliseconds(500));
        await Task.Delay(50);
        Assert.True(log.Reports.Length == 0, $"{description}: the watcher reported {log.Describe()} after the write");
    }

    [Fact]
    public async Task a13_a_polling_or_failed_watcher_does_not_observe_the_work_tree_and_reports_nothing_of_its_own()
    {
        var (repository, layout, sha) = await RepositoryAsync("a13");

        // Polling.
        var (polling, pollingLog) = Watch(layout, Options(), forcePolling: true);
        await AssertQuietWriteAsync(polling, pollingLog, repository, sha, "polling", RepositoryChangeKind.None);

        // Failed: the work-tree root cannot be restarted and falls back to polling.
        var (failed, failedLog) = Watch(layout, Options());
        failed.FailRestartForTest(new IOException("no more watches"));
        failed.TerminalErrorForTest(Ep07Support.WorkTreeRoot(failed));
        var notObserved = false;
        for (var i = 0; i < 100 && !notObserved; i++)
        {
            using (var probe = failed.SuppressDuringWrite())
                notObserved = !probe.IsWorkTreeObserved;
            if (!notObserved)
            {
                _clock.Advance(TimeSpan.FromMilliseconds(100));
                await Task.Delay(10);
            }
        }
        Assert.True(notObserved, "the work-tree root never fell back to polling");
        // The restart's own catch-up notice is not the write's: let it pass before the write starts. The root leaves the
        // watched set before the fallback's capture, which runs outside the watcher's lock, so wait for the restart's end.
        Assert.True(await Ep07Support.WaitAsync(() => failed.RestartsForTest > 0, TimeSpan.FromSeconds(5)), "no restart ended");
        _clock.Advance(TimeSpan.FromSeconds(1));
        await Task.Delay(500);
        await AssertQuietWriteAsync(failed, failedLog, repository, sha, "failed", RepositoryChangeKind.Refs);

        // A live work-tree root observes it, and Observed holds what it heard.
        var (live, _) = Watch(layout, Options());
        var write = live.SuppressDuringWrite();
        Assert.True(write.IsWorkTreeObserved, "a live work tree is observed");
        File.AppendAllText(Path.Combine(repository, "a.txt"), "edit");
        Assert.True(
            await Ep07Support.WaitAsync(() => write.Observed.HasFlag(RepositoryChangeKind.WorkingTree), TimeSpan.FromSeconds(5)),
            $"observed {write.Observed}"
        );
        write.Dispose();
        Assert.True(write.IsWorkTreeObserved);

        // A repository with no work tree is always observed.
        var barePath = await _environment.InitRepositoryAsync("a13-bare.git", "--bare");
        var bare = await Ep07Support.OpenAsync(_environment, barePath);
        var (bareWatcher, _) = Watch(bare, Options(), forcePolling: true);
        using var bareWrite = bareWatcher.SuppressDuringWrite();
        Assert.True(bareWrite.IsWorkTreeObserved);
    }

    [Fact]
    public async Task a14_report_full_after_write_false_reports_no_full_and_a_late_notice_as_its_own_kinds()
    {
        var (repository, layout, _) = await RepositoryAsync("a14");
        var refPath = Path.Combine(layout.GitDir, "refs", "heads", "x");
        var workFile = Path.Combine(repository, "a.txt");

        var (watcher, log) = Watch(layout, Options(reportFull: false));

        // The write's end reports nothing.
        using (watcher.SuppressDuringWrite())
            watcher.NotifyForTest(refPath);
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(log.Reports.Length == 0, $"a write reported {log.Describe()}");

        // A notice after the grace window is reported as its own kind.
        watcher.NotifyForTest(refPath);
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal([RepositoryChangeKind.Refs], log.Kinds);

        // Inside the grace window an observed kind is a late echo; any other kind is reported as itself, never as Full.
        log.Clear();
        using (watcher.SuppressDuringWrite())
            watcher.NotifyForTest(refPath);
        _clock.Advance(TimeSpan.FromMilliseconds(50));
        watcher.NotifyForTest(refPath);
        watcher.NotifyForTest(workFile);
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal([RepositoryChangeKind.WorkingTree], log.Kinds);

        // The default reports one Full after a write, as before.
        var (defaulted, defaultLog) = Watch(layout, Options(reportFull: true));
        using (defaulted.SuppressDuringWrite())
            defaulted.NotifyForTest(refPath);
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal([RepositoryChangeKind.Full], defaultLog.Kinds);
    }

    // A fetch writes no work-tree file: a work-tree notice heard while it is held is observed, yet an outside work-tree
    // edit inside the grace window after it is reported.
    [Fact]
    public async Task A_write_that_touches_no_work_tree_file_leaves_a_work_tree_edit_after_it_reported()
    {
        var (repository, layout, _) = await RepositoryAsync("no-work-tree");
        var refPath = Path.Combine(layout.GitDir, "refs", "heads", "x");
        var workFile = Path.Combine(repository, "a.txt");
        var (watcher, log) = Watch(layout, Options(reportFull: false));

        var write = watcher.SuppressDuringWrite(touchesWorkTree: false);
        watcher.NotifyForTest(refPath);
        watcher.NotifyForTest(workFile);
        write.Dispose();
        _clock.Advance(TimeSpan.FromMilliseconds(50));
        watcher.NotifyForTest(refPath);
        watcher.NotifyForTest(workFile);
        _clock.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(RepositoryChangeKind.Refs | RepositoryChangeKind.WorkingTree, write.Observed);
        Assert.Equal([RepositoryChangeKind.WorkingTree], log.Kinds);
    }
}

// A4-A8, A42-A44, A46, A50, A51, A54: the ignore filter through a real repository and real file system events.
[Trait("Category", "Timing")]
public sealed class Ep07IgnoreFilterAcceptanceTests : IDisposable
{
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(100);

    // The longest an event is held (2 s), the debounce, and slack for a loaded machine.
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(3500);

    private readonly GitTestEnvironment _environment = new();
    private readonly ManualClock _clock = new();

    public void Dispose() => _environment.Dispose();

    private async Task<(string Path, RepositoryLayout Layout)> RepositoryAsync(
        string name,
        string gitignore,
        params (string Path, string Content)[] files
    )
    {
        var path = await _environment.InitRepositoryAsync(name, "-b", "main");
        File.WriteAllText(Path.Combine(path, ".gitignore"), gitignore);
        foreach (var (file, content) in files)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(path, file))!);
            File.WriteAllText(Path.Combine(path, file), content);
        }
        await _environment.GitAsync(path, "add", "-A");
        await _environment.GitAsync(path, "commit", "-q", "-m", "initial");
        return (path, await Ep07Support.OpenAsync(_environment, path));
    }

    private Task<Ep07Probe> StartAsync(
        RepositoryLayout layout,
        Func<IReadOnlyList<string>, CancellationToken, Task<IReadOnlyList<bool>>>? check = null
    ) =>
        Ep07Probe.StartAsync(
            layout,
            new RepositoryWatcherOptions
            {
                Debounce = Debounce,
                IgnoreCheck = check ?? GitIgnoreCheck.Create(_environment.Runner, layout),
            }
        );

    private static async Task<bool> HearsAsync(Ep07Probe probe, TimeSpan timeout) =>
        await Ep07Support.WaitAsync(() => probe.Log.Has(RepositoryChangeKind.WorkingTree), timeout);

    // The watcher is alive and filtering does not swallow what it should report.
    private static async Task AssertHearsEditAsync(Ep07Probe probe, string repository)
    {
        probe.Log.Clear();
        File.AppendAllText(Path.Combine(repository, "a.txt"), "edit");
        Assert.True(await HearsAsync(probe, Settle), "an edit to a tracked file outside the ignored folder was not reported");
    }

    [Fact]
    public async Task a4_creating_changing_and_deleting_2000_files_under_an_ignored_directory_reports_no_change()
    {
        var (repository, layout) = await RepositoryAsync("a4", "ignored/\n", ("a.txt", "a"));
        using var probe = await StartAsync(layout);
        var directory = Path.Combine(repository, "ignored");
        Directory.CreateDirectory(directory);
        var files = Enumerable.Range(0, 2000).Select(i => Path.Combine(directory, $"f{i}.txt")).ToArray();

        foreach (var file in files)
            File.WriteAllText(file, "1");
        foreach (var file in files)
            File.AppendAllText(file, "2");
        Directory.Delete(directory, recursive: true);
        await Task.Delay(Settle);

        Assert.True(
            probe.Log.Reports.Length == 0,
            $"reported {probe.Log.Describe()} (overflows: {probe.Watcher.OverflowsForTest})"
        );
        await AssertHearsEditAsync(probe, repository);
    }

    [Fact]
    public async Task a5_editing_a_tracked_file_inside_an_ignored_directory_reports_working_tree()
    {
        var path = await _environment.InitRepositoryAsync("a5", "-b", "main");
        File.WriteAllText(Path.Combine(path, ".gitignore"), "vendor/\n");
        Directory.CreateDirectory(Path.Combine(path, "vendor"));
        File.WriteAllText(Path.Combine(path, "vendor", "tracked.txt"), "t");
        await _environment.GitAsync(path, "add", ".gitignore");
        await _environment.GitAsync(path, "add", "-f", "vendor/tracked.txt");
        await _environment.GitAsync(path, "commit", "-q", "-m", "initial");
        var layout = await Ep07Support.OpenAsync(_environment, path);
        using var probe = await StartAsync(layout);

        File.AppendAllText(Path.Combine(path, "vendor", "tracked.txt"), "edit");

        Assert.True(await HearsAsync(probe, Settle), $"reported {probe.Log.Describe()}");
    }

    [Fact]
    public async Task a6_an_ignored_untracked_file_is_quiet_and_a_negated_pattern_file_is_reported()
    {
        var (repository, layout) = await RepositoryAsync("a6", "*.log\n!keep.log\n", ("a.txt", "a"));
        File.WriteAllText(Path.Combine(repository, "debug.log"), "d");
        File.WriteAllText(Path.Combine(repository, "keep.log"), "k");
        using var probe = await StartAsync(layout);

        File.AppendAllText(Path.Combine(repository, "debug.log"), "more");
        await Task.Delay(Settle);
        Assert.True(probe.Log.Reports.Length == 0, $"debug.log reported {probe.Log.Describe()}");

        File.AppendAllText(Path.Combine(repository, "keep.log"), "more");
        Assert.True(await HearsAsync(probe, Settle), $"keep.log reported {probe.Log.Describe()}");
    }

    [Fact]
    public async Task a7_after_gitignore_stops_ignoring_a_directory_an_edit_under_it_is_reported()
    {
        var (repository, layout) = await RepositoryAsync("a7", "gen/\n", ("a.txt", "a"));
        Directory.CreateDirectory(Path.Combine(repository, "gen"));
        var generated = Path.Combine(repository, "gen", "out.txt");
        File.WriteAllText(generated, "1");
        using var probe = await StartAsync(layout);

        File.AppendAllText(generated, "2");
        await Task.Delay(Settle);
        Assert.True(probe.Log.Reports.Length == 0, $"the ignored directory reported {probe.Log.Describe()}");

        File.WriteAllText(Path.Combine(repository, ".gitignore"), "");
        Assert.True(await HearsAsync(probe, Settle), "the .gitignore edit was not reported");
        await Task.Delay(500);
        probe.Log.Clear();

        File.AppendAllText(generated, "3");
        Assert.True(await HearsAsync(probe, Settle), "an edit under the no-longer-ignored directory was not reported");
    }

    [Fact]
    public async Task a8_a_check_that_throws_exits_non_zero_or_takes_too_long_reports_working_tree()
    {
        var (repository, layout) = await RepositoryAsync("a8", "", ("a.txt", "a"));
        var file = Path.Combine(repository, "a.txt");

        // Throws.
        using (
            var probe = await StartAsync(
                layout,
                (_, _) => Task.FromException<IReadOnlyList<bool>>(new InvalidOperationException("the check failed"))
            )
        )
        {
            probe.Watcher.NotifyForTest(file);
            Assert.True(await HearsAsync(probe, Settle), $"a throwing check: {probe.Log.Describe()}");
        }

        // Exits non-zero: git is asked about a directory that is no repository.
        var plain = _environment.CreateDirectory("plain");
        var fakeGit = _environment.CreateDirectory(Path.Combine("plain", ".git"));
        File.WriteAllText(Path.Combine(plain, "n.txt"), "n");
        var bogus = new RepositoryLayout(plain, fakeGit, fakeGit, false, false, false, ObjectFormat.Sha1, RefStorage.Files);
        var failing = GitIgnoreCheck.Create(_environment.Runner, bogus);
        var threw = false;
        try
        {
            await failing(["n.txt"], CancellationToken.None);
        }
        catch (Exception)
        {
            threw = true;
        }
        Assert.True(threw, "the bogus work tree should make git check-ignore fail");
        using (var probe = await StartAsync(bogus, failing))
        {
            probe.Watcher.NotifyForTest(Path.Combine(plain, "n.txt"));
            Assert.True(await HearsAsync(probe, Settle), $"a non-zero exit: {probe.Log.Describe()}");
        }

        // Takes longer than 2 s, on a clock the test moves.
        var started = new TaskCompletionSource();
        var watcher = Ep07Support.NewWatcher(
            layout,
            new RepositoryWatcherOptions
            {
                Debounce = Debounce,
                IgnoreCheck = async (_, token) =>
                {
                    started.TrySetResult();
                    await Task.Delay(Timeout.Infinite, token);
                    return [];
                },
            },
            _clock
        );
        using (watcher)
        {
            var log = new Ep07Log(watcher, () => _clock.Elapsed);
            watcher.Start();
            watcher.NotifyForTest(file);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            for (var i = 0; i < 40 && !log.Has(RepositoryChangeKind.WorkingTree); i++)
            {
                _clock.Advance(TimeSpan.FromMilliseconds(250));
                await Task.Delay(10);
            }
            Assert.True(log.Has(RepositoryChangeKind.WorkingTree), $"a slow check: {log.Describe()}");
            Assert.True(_clock.Elapsed <= TimeSpan.FromSeconds(3), $"reported only after {_clock.Elapsed}");
        }
    }

    private async Task<(RepositoryChangeKind Reported, int Failures, int Batches)> BatchAsync(
        string repository,
        RepositoryLayout layout,
        params string[] edited
    )
    {
        var inner = GitIgnoreCheck.Create(_environment.Runner, layout);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = 1;
        var failures = 0;
        var batches = 0;
        using var probe = await StartAsync(
            layout,
            async (paths, token) =>
            {
                Interlocked.Increment(ref batches);
                // The first batch holds at the gate, so the events that follow wait together for the next one.
                if (Interlocked.Exchange(ref first, 0) == 1)
                    await gate.Task;
                try
                {
                    return await inner(paths, token);
                }
                catch (Exception)
                {
                    Interlocked.Increment(ref failures);
                    throw;
                }
            }
        );
        probe.Watcher.NotifyForTest(Path.Combine(repository, "primer.ign"));
        Assert.True(
            await Ep07Support.WaitAsync(() => Volatile.Read(ref batches) >= 1, TimeSpan.FromSeconds(5)),
            "no batch started"
        );
        foreach (var name in edited)
            probe.Watcher.NotifyForTest(Path.Combine(repository, name));
        gate.SetResult();
        await Task.Delay(Settle);
        return (probe.Log.Union, Volatile.Read(ref failures), Volatile.Read(ref batches));
    }

    [Fact]
    public async Task a42_a_batch_with_a_submodule_edit_a_junction_path_and_an_ignored_file_does_not_fail()
    {
        var source = await _environment.InitRepositoryAsync("a42-source", "-b", "main");
        await _environment.CommitFileAsync(source, "lib.txt", "lib", "lib");
        var (repository, layout) = await RepositoryAsync("a42", "*.ign\n", ("a.txt", "a"));
        await _environment.GitAsync(repository, "-c", "protocol.file.allow=always", "submodule", "add", "-q", source, "sub");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "submodule");
        var outside = _environment.CreateDirectory("a42-outside");
        File.WriteAllText(Path.Combine(outside, "x.txt"), "x");
        Assert.True(
            GitTestEnvironment.TryCreateDirectoryLink(Path.Combine(repository, "link"), outside, out var error),
            $"no junction: {error}"
        );
        File.WriteAllText(Path.Combine(repository, "edge.ign"), "e");
        File.WriteAllText(Path.Combine(repository, "primer.ign"), "p");
        File.AppendAllText(Path.Combine(repository, "sub", "lib.txt"), "edit");
        File.AppendAllText(Path.Combine(outside, "x.txt"), "edit");
        File.AppendAllText(Path.Combine(repository, "edge.ign"), "edit");

        var together = await BatchAsync(repository, layout, "sub/lib.txt", "link/x.txt", "edge.ign");
        Assert.Equal(0, together.Failures);
        Assert.True(together.Reported.HasFlag(RepositoryChangeKind.WorkingTree), $"together: {together.Reported}");

        var ignored = await BatchAsync(repository, layout, "edge.ign");
        Assert.Equal(0, ignored.Failures);
        Assert.Equal(RepositoryChangeKind.None, ignored.Reported);

        var submodule = await BatchAsync(repository, layout, "sub/lib.txt");
        Assert.Equal(0, submodule.Failures);
        Assert.True(submodule.Reported.HasFlag(RepositoryChangeKind.WorkingTree), $"submodule: {submodule.Reported}");

        var junction = await BatchAsync(repository, layout, "link/x.txt");
        Assert.Equal(0, junction.Failures);
        Assert.True(junction.Reported.HasFlag(RepositoryChangeKind.WorkingTree), $"junction: {junction.Reported}");
    }

    [Fact]
    public async Task a43_an_edit_is_reported_while_every_scheduler_slot_of_the_lane_is_held()
    {
        var (repository, layout) = await RepositoryAsync("a43", "", ("a.txt", "a"));
        var scheduler = new GitProcessScheduler(globalLimit: 8, repositoryLimit: 2);
        var runner = new GitRunner(
            _environment.Runner.Git,
            new GitRunnerOptions { Isolation = _environment.Runner.Options.Isolation, Scheduler = scheduler }
        );
        using var cancellation = new CancellationTokenSource();
        var holders = Enumerable
            .Range(0, 2)
            .Select(_ =>
                runner.RunAsync(new GitInvocation(repository, ["-c", "alias.hold=!sleep 60", "hold"]), cancellation.Token)
            )
            .ToArray();
        try
        {
            Assert.True(
                await Ep07Support.WaitAsync(() => scheduler.Snapshot().Holders.Count >= 2, TimeSpan.FromSeconds(20)),
                "the lane's slots were not taken"
            );
            var queued = runner.RunAsync(new GitInvocation(repository, ["rev-parse", "HEAD"]), cancellation.Token);
            await Task.Delay(500);
            Assert.False(queued.IsCompleted, "a command through the scheduler should wait while the lane is full");

            using var probe = await StartAsync(layout, GitIgnoreCheck.Create(runner, layout));
            var edited = probe.Elapsed;
            File.AppendAllText(Path.Combine(repository, "a.txt"), "edit");
            var heard = await HearsAsync(probe, TimeSpan.FromSeconds(5));
            Assert.True(heard, "the edit was never reported");
            var latency = probe.Log.Reports.First(report => report.Kinds.HasFlag(RepositoryChangeKind.WorkingTree)).At - edited;
            // The debounce plus 1 s, with 0.5 s of slack for the event's own delivery.
            Assert.True(latency <= Debounce + TimeSpan.FromSeconds(1.5), $"reported after {latency}");
        }
        finally
        {
            cancellation.Cancel();
            foreach (var holder in holders)
            {
                try
                {
                    await holder;
                }
                catch (Exception) { }
            }
        }
    }

    [Fact]
    public async Task a44_after_a_batch_fails_its_paths_are_not_sent_again_until_the_cache_clears()
    {
        var (repository, layout) = await RepositoryAsync("a44", "", ("a.txt", "a"));
        var bad = Path.Combine(repository, "bad.txt");
        File.WriteAllText(bad, "b");
        var sent = new ConcurrentQueue<string[]>();
        using var probe = await StartAsync(
            layout,
            (paths, _) =>
            {
                sent.Enqueue([.. paths]);
                return paths.Contains("bad.txt")
                    ? Task.FromException<IReadOnlyList<bool>>(new InvalidOperationException("boom"))
                    : Task.FromResult<IReadOnlyList<bool>>([.. paths.Select(_ => true)]);
            }
        );

        probe.Watcher.NotifyForTest(bad);
        Assert.True(await HearsAsync(probe, Settle), "the failed batch's event was not reported");
        Assert.Equal(1, sent.Count(paths => paths.Contains("bad.txt")));

        // Later events are reported at once, and the check does not see the path.
        probe.Log.Clear();
        var again = probe.Elapsed;
        probe.Watcher.NotifyForTest(bad);
        Assert.True(await HearsAsync(probe, TimeSpan.FromSeconds(1)), "the later event was not reported at once");
        Assert.True(probe.Log.Reports[0].At - again < TimeSpan.FromSeconds(1.5), $"took {probe.Log.Reports[0].At - again}");
        Assert.Equal(1, sent.Count(paths => paths.Contains("bad.txt")));

        // A cache clear gives the path a fresh chance.
        probe.Watcher.ClearIgnoreCache();
        probe.Watcher.NotifyForTest(bad);
        Assert.True(
            await Ep07Support.WaitAsync(() => sent.Count(paths => paths.Contains("bad.txt")) == 2, TimeSpan.FromSeconds(5)),
            "the path was not sent again after the clear"
        );
    }

    [Fact]
    public async Task a46_failing_batches_trace_one_failing_since_line_at_most_every_ten_seconds_with_the_batch_count()
    {
        var (repository, layout) = await RepositoryAsync("a46", "", ("a.txt", "a"));
        const int events = 40;
        for (var i = 0; i < events; i++)
            File.WriteAllText(Path.Combine(repository, $"f{i}.txt"), "x");
        var calls = 0;
        var listener = new Ep07TraceListener(() => _clock.Elapsed);
        Trace.Listeners.Add(listener);
        try
        {
            using var watcher = Ep07Support.NewWatcher(
                layout,
                new RepositoryWatcherOptions
                {
                    Debounce = Debounce,
                    IgnoreCheck = (_, _) =>
                    {
                        Interlocked.Increment(ref calls);
                        return Task.FromException<IReadOnlyList<bool>>(new InvalidOperationException("boom"));
                    },
                },
                _clock
            );
            watcher.Start();
            for (var i = 0; i < events; i++)
            {
                watcher.NotifyForTest(Path.Combine(repository, $"f{i}.txt"));
                Assert.True(
                    await Ep07Support.WaitAsync(() => Volatile.Read(ref calls) >= i + 1, TimeSpan.FromSeconds(5)),
                    $"batch {i} never ran"
                );
                await Task.Delay(30);
                _clock.Advance(TimeSpan.FromSeconds(1));
            }
        }
        finally
        {
            Trace.Listeners.Remove(listener);
        }

        var lines = listener
            .Lines.Where(line =>
                line.Text.Contains(_environment.Root, StringComparison.Ordinal)
                && line.Text.Contains("failing since", StringComparison.OrdinalIgnoreCase)
            )
            .ToArray();
        Assert.True(
            lines.Length is >= 2 and <= 5,
            $"{lines.Length} lines over {events} s: {string.Join(" | ", lines.Select(line => $"{line.At.TotalSeconds:F0}s {line.Text}"))}"
        );
        var counts = new List<int>();
        foreach (var line in lines)
        {
            var match = Regex.Match(line.Text, @"(\d+)\s+batch", RegexOptions.IgnoreCase);
            Assert.True(match.Success, $"no batch count in: {line.Text}");
            counts.Add(int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture));
        }
        Assert.All(counts, count => Assert.True(count >= 1));
        Assert.Equal(counts.OrderBy(count => count).ToArray(), counts.ToArray());
        for (var i = 1; i < lines.Length; i++)
            Assert.True(
                lines[i].At - lines[i - 1].At >= TimeSpan.FromSeconds(10),
                $"lines at {lines[i - 1].At} and {lines[i].At}"
            );
    }

    [Fact]
    public async Task a50_an_edit_is_reported_while_the_ignore_cache_is_cleared_every_50_ms()
    {
        var (repository, layout) = await RepositoryAsync("a50", "ignored/\n", ("a.txt", "a"));
        using var probe = await StartAsync(layout);
        using var stop = new CancellationTokenSource();
        var clearing = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                probe.Watcher.ClearIgnoreCache();
                await Task.Delay(50);
            }
        });
        try
        {
            for (var i = 0; i < 5; i++)
            {
                probe.Log.Clear();
                var edited = probe.Elapsed;
                File.AppendAllText(Path.Combine(repository, "a.txt"), $"edit {i}");
                Assert.True(await HearsAsync(probe, TimeSpan.FromSeconds(6)), $"edit {i} was never reported");
                var latency =
                    probe.Log.Reports.First(report => report.Kinds.HasFlag(RepositoryChangeKind.WorkingTree)).At - edited;
                // 2 s plus the debounce, with 0.5 s of slack for the event's own delivery.
                Assert.True(
                    latency <= TimeSpan.FromSeconds(2) + Debounce + TimeSpan.FromSeconds(0.5),
                    $"edit {i} was reported after {latency}"
                );
                await Task.Delay(300);
            }
        }
        finally
        {
            stop.Cancel();
            await clearing;
        }
    }

    [Fact]
    public async Task a51_deleting_an_ignored_directory_and_writing_2000_files_into_it_again_reports_no_change()
    {
        var (repository, layout) = await RepositoryAsync("a51", "build/\n", ("a.txt", "a"));
        var build = Path.Combine(repository, "build");
        Directory.CreateDirectory(build);
        File.WriteAllText(Path.Combine(build, "seed.txt"), "s");
        using var probe = await StartAsync(layout);

        // The directory's verdict is known first.
        File.AppendAllText(Path.Combine(build, "seed.txt"), "more");
        await Task.Delay(Settle);
        Assert.True(probe.Log.Reports.Length == 0, $"the ignored directory reported {probe.Log.Describe()}");

        Directory.Delete(build, recursive: true);
        // Long enough for the deletion's own events to be judged while the directory is gone, as in a clean build.
        await Task.Delay(1000);
        Directory.CreateDirectory(build);
        for (var i = 0; i < 2000; i++)
            File.WriteAllText(Path.Combine(build, $"f{i}.txt"), "x");
        await Task.Delay(Settle);

        Assert.True(
            probe.Log.Reports.Length == 0,
            $"reported {probe.Log.Describe()} (overflows: {probe.Watcher.OverflowsForTest})"
        );
        await AssertHearsEditAsync(probe, repository);
    }

    [Fact]
    public async Task a54_an_overflow_on_either_root_a_root_restart_and_a_clear_each_clear_the_ignore_cache()
    {
        foreach (var trigger in new[] { "overflow-work-tree", "overflow-git", "restart-work-tree", "restart-git", "clear" })
        {
            var (repository, layout) = await RepositoryAsync($"a54-{trigger}", "", ("a.txt", "a"));
            var path = Path.Combine(repository, "p.txt");
            File.WriteAllText(path, "p");
            var sent = new ConcurrentQueue<string[]>();
            using var probe = await StartAsync(
                layout,
                (paths, _) =>
                {
                    sent.Enqueue([.. paths]);
                    // The first batch fails, so its path is cached as not droppable until the cache clears.
                    return sent.Count == 1
                        ? Task.FromException<IReadOnlyList<bool>>(new InvalidOperationException("boom"))
                        : Task.FromResult<IReadOnlyList<bool>>([.. paths.Select(_ => true)]);
                }
            );

            probe.Watcher.NotifyForTest(path);
            Assert.True(
                await Ep07Support.WaitAsync(() => sent.Count == 1, TimeSpan.FromSeconds(5)),
                $"{trigger}: no first batch"
            );
            await Task.Delay(500);
            probe.Watcher.NotifyForTest(path);
            await Task.Delay(600);
            Assert.True(sent.Count == 1, $"{trigger}: the cached path was sent again before any clear");

            switch (trigger)
            {
                case "overflow-work-tree":
                    probe.Watcher.OverflowForTest(Ep07Support.WorkTreeRoot(probe.Watcher));
                    break;
                case "overflow-git":
                    probe.Watcher.OverflowForTest(Ep07Support.GitRoot(probe.Watcher));
                    break;
                case "restart-work-tree":
                    probe.Watcher.TerminalErrorForTest(Ep07Support.WorkTreeRoot(probe.Watcher));
                    break;
                case "restart-git":
                    probe.Watcher.TerminalErrorForTest(Ep07Support.GitRoot(probe.Watcher));
                    break;
                default:
                    probe.Watcher.ClearIgnoreCache();
                    break;
            }

            var cleared = false;
            var watch = Stopwatch.StartNew();
            while (!cleared && watch.Elapsed < TimeSpan.FromSeconds(8))
            {
                probe.Watcher.NotifyForTest(path);
                await Task.Delay(150);
                cleared = sent.Count >= 2;
            }
            Assert.True(cleared, $"{trigger}: the path was never sent again, so the cache was not cleared");
        }
    }
}

// A30, A53: pausing a polling watcher.
[Trait("Category", "Timing")]
public sealed class Ep07PollingAcceptanceTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();
    private readonly ManualClock _clock = new();
    private readonly List<RepositoryWatcher> _watchers = [];

    public void Dispose()
    {
        foreach (var watcher in _watchers)
            watcher.Dispose();
        _environment.Dispose();
    }

    private async Task<(string Path, RepositoryLayout Layout, string Sha)> RepositoryAsync(string name)
    {
        var path = await _environment.InitRepositoryAsync(name, "-b", "main");
        var sha = await _environment.CommitFileAsync(path, "a.txt", "a", "first");
        return (path, await Ep07Support.OpenAsync(_environment, path), sha);
    }

    [Fact]
    public async Task a30_a_paused_polling_watcher_captures_nothing_and_polls_at_once_when_resumed()
    {
        var (repository, layout, sha) = await RepositoryAsync("a30");
        var interval = TimeSpan.FromSeconds(1);
        var debounce = TimeSpan.FromMilliseconds(100);
        var watcher = Ep07Support.NewWatcher(
            layout,
            new RepositoryWatcherOptions { Debounce = debounce, PollingInterval = interval },
            _clock,
            forcePolling: true
        );
        _watchers.Add(watcher);
        var log = new Ep07Log(watcher, () => _clock.Elapsed);
        watcher.Start();
        watcher.PollingPaused = true;
        var baseline = watcher.SnapshotsForTest;
        log.Clear();

        for (var i = 0; i < 5; i++)
            _clock.Advance(interval);
        Assert.Equal(baseline, watcher.SnapshotsForTest);
        Assert.True(log.Reports.Length == 0, $"a paused watcher reported {log.Describe()}");

        // Something changes meanwhile; resuming polls at once and reports it.
        File.WriteAllText(Path.Combine(layout.GitDir, "refs", "heads", "polled"), sha + "\n");
        watcher.PollingPaused = false;
        _clock.Advance(TimeSpan.Zero);
        Assert.True(watcher.SnapshotsForTest > baseline, "resuming did not poll at once");
        _clock.Advance(debounce + debounce);
        Assert.True(log.Has(RepositoryChangeKind.Refs), $"the change made while paused was not reported: {log.Describe()}");
    }

    [Fact]
    public async Task a53_resuming_polling_returns_without_reading_the_file_system_and_the_poll_runs_on_the_timer_thread()
    {
        var (_, layout, _) = await RepositoryAsync("a53");
        var watcher = new RepositoryWatcher(layout, new RepositoryWatcherOptions(), forcePolling: true);
        _watchers.Add(watcher);
        watcher.Start();
        watcher.PollingPaused = true;

        var captureThread = 0;
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        watcher.CaptureHookForTest = () =>
        {
            Volatile.Write(ref captureThread, Environment.CurrentManagedThreadId);
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(30));
        };
        try
        {
            // A dedicated thread, whose id no pool thread shares.
            var callerThread = 0;
            using var returned = new ManualResetEventSlim();
            var caller = new Thread(() =>
            {
                callerThread = Environment.CurrentManagedThreadId;
                watcher.PollingPaused = false;
                returned.Set();
            });
            caller.Start();

            // A capture on the calling thread would block here, in the hook, and never return.
            Assert.True(
                returned.Wait(TimeSpan.FromSeconds(3)),
                "the setter blocked: it read the file system on the calling thread"
            );
            Assert.True(entered.Wait(TimeSpan.FromSeconds(10)), "no poll followed");
            Assert.NotEqual(callerThread, Volatile.Read(ref captureThread));
        }
        finally
        {
            release.Set();
        }
    }
}

// A19, A21, A22: the capped and first-entry status reads.
public sealed class Ep07StatusAcceptanceTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    public void Dispose() => _environment.Dispose();

    private async Task<(string Path, RepositoryLayout Layout)> RepositoryAsync(string name, params string[] files)
    {
        var path = await _environment.InitRepositoryAsync(name, "-b", "main");
        foreach (var file in files)
            await _environment.CommitFileAsync(path, file, file, $"add {file}");
        return (path, await Ep07Support.OpenAsync(_environment, path));
    }

    private static readonly StatusOptions Capped = new() { UntrackedLimit = 10_000 };

    [Fact]
    public async Task a21_the_capped_read_returns_all_tracked_entries_and_10000_untracked_ones()
    {
        var (repository, layout) = await RepositoryAsync("a21", "t1.txt", "t2.txt", "t3.txt");
        foreach (var file in new[] { "t1.txt", "t2.txt", "t3.txt" })
            File.AppendAllText(Path.Combine(repository, file), "changed");

        // Exactly the cap: not truncated.
        Ep07Support.WriteFiles(Path.Combine(repository, "untracked"), 10_000, "u");
        var exact = await GitStatus.ReadAsync(_environment.Runner, layout, Capped);
        Assert.False(exact.IsUntrackedTruncated);
        Assert.Equal(3, exact.Entries.Count(entry => !entry.IsUntracked));
        Assert.Equal(10_000, exact.Entries.Count(entry => entry.IsUntracked));

        // Fifty more: truncated at the cap, with every tracked entry.
        Ep07Support.WriteFiles(Path.Combine(repository, "more"), 50, "m");
        var over = await GitStatus.ReadAsync(_environment.Runner, layout, Capped);
        Assert.True(over.IsUntrackedTruncated);
        Assert.Equal(3, over.Entries.Count(entry => !entry.IsUntracked));
        Assert.Equal(10_000, over.Entries.Count(entry => entry.IsUntracked));
    }

    [Fact]
    public async Task a22_the_capped_read_never_caps_tracked_entries()
    {
        var (repository, layout) = await RepositoryAsync("a22");
        Ep07Support.WriteFiles(Path.Combine(repository, "tracked"), 12_000, "t", directories: 50);
        await _environment.GitAsync(repository, "add", "-A");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "tracked");
        Parallel.ForEach(
            Directory.EnumerateFiles(Path.Combine(repository, "tracked"), "*", SearchOption.AllDirectories),
            file => File.AppendAllText(file, "changed")
        );
        Ep07Support.WriteFiles(Path.Combine(repository, "untracked"), 20_000, "u");

        var status = await GitStatus.ReadAsync(_environment.Runner, layout, Capped);

        Assert.Equal(12_000, status.Entries.Count(entry => !entry.IsUntracked));
        Assert.Equal(10_000, status.Entries.Count(entry => entry.IsUntracked));
        Assert.True(status.IsUntrackedTruncated);
    }

    [Fact]
    public async Task a19_the_first_entry_read_answers_and_stops_git_in_a_work_tree_with_50000_untracked_files()
    {
        // Clean: no changes.
        var (_, clean) = await RepositoryAsync("a19-clean", "a.txt");
        Assert.False(await GitStatus.HasChangesAsync(_environment.Runner, clean));

        // A tracked change.
        var (tracked, trackedLayout) = await RepositoryAsync("a19-tracked", "a.txt");
        File.AppendAllText(Path.Combine(tracked, "a.txt"), "changed");
        Assert.True(await GitStatus.HasChangesAsync(_environment.Runner, trackedLayout));

        // 50,000 untracked files: one answer, and git is stopped after its first record.
        var (repository, layout) = await RepositoryAsync("a19-big", "a.txt");
        Ep07Support.WriteFiles(Path.Combine(repository, "untracked"), 50_000, "u", directories: 50);
        Assert.True(await GitStatus.HasChangesAsync(_environment.Runner, layout));
        var (hasChanges, run) = await GitStatus.ReadFirstEntryAsync(_environment.Runner, layout);
        Assert.True(hasChanges);
        Assert.True(run.IsTruncated, "git was not stopped after the first record");
        Assert.True(run.Success);
    }
}

// A32: listing branches without the tracking field.
public sealed class Ep07BranchListingAcceptanceTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();
    private readonly Recorder _runs = new();

    public void Dispose() => _environment.Dispose();

    private sealed class Recorder : IGitRunObserver
    {
        private readonly List<string> _arguments = [];

        public string[] Arguments
        {
            get
            {
                lock (_arguments)
                    return [.. _arguments];
            }
        }

        public void Clear()
        {
            lock (_arguments)
                _arguments.Clear();
        }

        public void OnStarted(GitRunStarted run)
        {
            lock (_arguments)
                _arguments.AddRange(run.Arguments);
        }

        public void OnCompleted(GitRunCompleted run) { }
    }

    [Fact]
    public async Task a32_listing_without_tracking_passes_no_track_field_reads_zero_counts_and_keeps_upstream_gone()
    {
        var origin = await _environment.InitRepositoryAsync("origin", "-b", "main");
        var first = await _environment.CommitFileAsync(origin, "a.txt", "a", "first");
        await _environment.GitAsync(_environment.Root, "clone", "-q", origin, "clone");
        var clone = Path.Combine(_environment.Root, "clone");
        // One commit ahead of origin/main.
        await _environment.CommitFileAsync(clone, "b.txt", "b", "local");
        // A branch whose upstream ref is deleted afterwards.
        await _environment.GitAsync(clone, "update-ref", "refs/remotes/origin/vanished", first);
        await _environment.GitAsync(clone, "branch", "-q", "--track", "orphan", "origin/vanished");
        await _environment.GitAsync(clone, "update-ref", "-d", "refs/remotes/origin/vanished");
        var layout = await Ep07Support.OpenAsync(_environment, clone);
        var runner = new GitRunner(
            _environment.Runner.Git,
            new GitRunnerOptions { Isolation = _environment.Runner.Options.Isolation, Observer = _runs }
        );

        // The control: the default listing reads tracking.
        var withTracking = await GitListing.BranchesAsync(runner, layout);
        Assert.Contains(_runs.Arguments, argument => argument.Contains("upstream:track", StringComparison.Ordinal));
        Assert.Equal(1, withTracking.Single(branch => branch.Name == "main" && !branch.IsRemote).Ahead);
        Assert.True(withTracking.Single(branch => branch.Name == "orphan").UpstreamGone);

        _runs.Clear();
        var without = await GitListing.BranchesAsync(runner, layout, new BranchListingOptions { IncludeTracking = false });

        Assert.NotEmpty(_runs.Arguments);
        Assert.DoesNotContain(_runs.Arguments, argument => argument.Contains("upstream:track", StringComparison.Ordinal));
        var main = without.Single(branch => branch.Name == "main" && !branch.IsRemote);
        Assert.Equal(0, main.Ahead);
        Assert.Equal(0, main.Behind);
        Assert.False(main.UpstreamGone);
        var orphan = without.Single(branch => branch.Name == "orphan");
        Assert.Equal(0, orphan.Ahead);
        Assert.Equal(0, orphan.Behind);
        Assert.True(orphan.UpstreamGone);
    }
}
