using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Threading.Channels;
using Darkraise.Git.Layout;
using Darkraise.Git.Watching;

namespace Darkraise.Tests.Git;

public sealed class RepositoryWatcherTests : IDisposable
{
    private static readonly RepositoryWatcherOptions Fast = new() { Debounce = TimeSpan.FromMilliseconds(150) };

    private readonly GitTestEnvironment _environment = new();
    private readonly List<RepositoryWatcher> _watchers = [];

    private sealed class Events
    {
        private readonly Channel<RepositoryChangeKind> _channel = Channel.CreateUnbounded<RepositoryChangeKind>();

        public Events(RepositoryWatcher watcher) => watcher.Changed += (_, e) => _channel.Writer.TryWrite(e.Kinds);

        public int Count { get; private set; }

        // Ors reported kinds together until the condition holds or the time runs out.
        public async Task<RepositoryChangeKind> WaitForAsync(RepositoryChangeKind expected, TimeSpan? timeout = null)
        {
            var seen = RepositoryChangeKind.None;
            using var cancellation = new CancellationTokenSource(timeout ?? TimeSpan.FromSeconds(5));
            try
            {
                while ((seen & expected) != expected)
                {
                    seen |= await _channel.Reader.ReadAsync(cancellation.Token);
                    Count++;
                }
            }
            catch (OperationCanceledException) { }
            return seen;
        }

        public async Task<RepositoryChangeKind> CollectAsync(TimeSpan period)
        {
            var seen = RepositoryChangeKind.None;
            using var cancellation = new CancellationTokenSource(period);
            try
            {
                while (true)
                {
                    seen |= await _channel.Reader.ReadAsync(cancellation.Token);
                    Count++;
                }
            }
            catch (OperationCanceledException) { }
            return seen;
        }
    }

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    private async Task<string> RepositoryAsync(string name = "repo")
    {
        var repository = await _environment.InitRepositoryAsync(name);
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first");
        return repository;
    }

    private (RepositoryWatcher Watcher, Events Events) Start(
        RepositoryLayout layout,
        RepositoryWatcherOptions? options = null,
        bool forcePolling = false
    )
    {
        var watcher = new RepositoryWatcher(layout, options ?? Fast, forcePolling);
        _watchers.Add(watcher);
        var events = new Events(watcher);
        watcher.Start();
        return (watcher, events);
    }

    [Fact]
    public async Task Private_ref_writes_are_reported_as_private_refs_only()
    {
        var repository = await RepositoryAsync();
        var (_, events) = Start(await LayoutAsync(repository), Fast with { PrivateRefPrefixes = ["refs/sourced/backups/"] });

        await _environment.GitAsync(repository, "update-ref", "refs/sourced/backups/1", "HEAD");
        var backup = await events.WaitForAsync(RepositoryChangeKind.PrivateRefs);
        backup |= await events.CollectAsync(TimeSpan.FromMilliseconds(600));
        await _environment.GitAsync(repository, "branch", "feature");
        var branch = await events.WaitForAsync(RepositoryChangeKind.Refs);

        Assert.Equal(RepositoryChangeKind.PrivateRefs, backup);
        Assert.True(branch.HasFlag(RepositoryChangeKind.Refs), branch.ToString());
    }

    [Theory]
    [InlineData("sourced/backups/")]
    [InlineData("refs/sourced/backups")]
    [InlineData("refs/")]
    [InlineData("refs//")]
    [InlineData("refs/sourced\\backups/")]
    public async Task Private_ref_prefixes_are_validated(string prefix)
    {
        var layout = await LayoutAsync(await RepositoryAsync());

        Assert.Throws<ArgumentException>(() =>
            new RepositoryWatcher(layout, new RepositoryWatcherOptions { PrivateRefPrefixes = [prefix] })
        );
    }

    [Fact]
    public async Task A_work_tree_edit_is_reported_as_a_working_tree_change_only()
    {
        var repository = await RepositoryAsync();
        var (_, events) = Start(await LayoutAsync(repository));

        await File.WriteAllTextAsync(Path.Combine(repository, "a.txt"), "edited\n");

        Assert.Equal(RepositoryChangeKind.WorkingTree, await events.WaitForAsync(RepositoryChangeKind.WorkingTree));
        Assert.Equal(RepositoryChangeKind.None, await events.CollectAsync(TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public async Task Git_writes_are_classified_by_what_they_touch()
    {
        var repository = await RepositoryAsync();
        var (_, events) = Start(await LayoutAsync(repository));

        await _environment.GitAsync(repository, "branch", "feature");
        var branch = await events.WaitForAsync(RepositoryChangeKind.Refs);
        branch |= await events.CollectAsync(TimeSpan.FromMilliseconds(600));
        await _environment.GitAsync(repository, "config", "user.name", "Someone");
        var config = await events.WaitForAsync(RepositoryChangeKind.Config);
        await _environment.GitAsync(repository, "symbolic-ref", "HEAD", "refs/heads/feature");
        var head = await events.WaitForAsync(RepositoryChangeKind.Head);

        Assert.Equal(RepositoryChangeKind.Refs, branch);
        Assert.Equal(RepositoryChangeKind.Config, config);
        Assert.True(head.HasFlag(RepositoryChangeKind.Head), head.ToString());
    }

    [Fact]
    public async Task Lock_files_and_visual_studio_state_are_ignored()
    {
        var repository = await RepositoryAsync();
        var (_, events) = Start(await LayoutAsync(repository));

        var lockFile = Path.Combine(repository, ".git", "refs", "heads", "feature.lock");
        await File.WriteAllTextAsync(lockFile, "");
        File.Delete(lockFile);
        Directory.CreateDirectory(Path.Combine(repository, ".vs"));
        await File.WriteAllTextAsync(Path.Combine(repository, ".vs", "state.json"), "{}");

        Assert.Equal(RepositoryChangeKind.None, await events.CollectAsync(TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public async Task A_flood_of_changes_becomes_one_event()
    {
        var repository = await RepositoryAsync();
        var debounce = TimeSpan.FromSeconds(2);
        var (_, events) = Start(await LayoutAsync(repository), new RepositoryWatcherOptions { Debounce = debounce });

        var folder = Path.Combine(repository, "node_modules");
        Directory.CreateDirectory(folder);
        var stalls = 0;
        var previous = Stopwatch.GetTimestamp();
        for (var i = 0; i < 300; i++)
        {
            await File.WriteAllTextAsync(Path.Combine(folder, $"f{i}.js"), "x");
            if (Stopwatch.GetElapsedTime(previous) >= debounce / 2)
                stalls++;
            previous = Stopwatch.GetTimestamp();
        }

        var kinds = await events.WaitForAsync(RepositoryChangeKind.WorkingTree);
        kinds |= await events.CollectAsync(debounce + TimeSpan.FromSeconds(1));

        Assert.Equal(RepositoryChangeKind.WorkingTree, kinds);
        // A pause in the writes of half the interval or more is allowed to split the flood, one report per pause.
        Assert.InRange(events.Count, 1, 1 + stalls);
    }

    [Fact]
    public async Task A_suppressed_write_ends_with_one_full_refresh()
    {
        var repository = await RepositoryAsync();
        var (watcher, events) = Start(await LayoutAsync(repository));

        using (watcher.SuppressDuringWrite())
        {
            await _environment.CommitFileAsync(repository, "b.txt", "b\n", "second");
            Assert.Equal(RepositoryChangeKind.None, await events.CollectAsync(TimeSpan.FromSeconds(1)));
        }

        Assert.Equal(RepositoryChangeKind.Full, await events.CollectAsync(TimeSpan.FromSeconds(1)));
        Assert.Equal(1, events.Count);
    }

    [Fact]
    public async Task A_buffer_overflow_asks_for_a_full_refresh()
    {
        var (watcher, events) = Start(await LayoutAsync(await RepositoryAsync()));
        var before = watcher.WatchersForTest;

        watcher.OverflowForTest(GitRoot(watcher));
        var kinds = await events.WaitForAsync(RepositoryChangeKind.Full);

        Assert.Equal(RepositoryChangeKind.Full, kinds);
        // An overflow leaves the watcher running, so it is kept rather than restarted.
        Assert.Equal(before, watcher.WatchersForTest);
    }

    [Fact]
    public async Task A_root_that_cannot_be_watched_again_is_dropped_and_traced_and_the_watcher_lives_on()
    {
        var marker = Guid.NewGuid().ToString("N");
        var listener = new RecordingTraceListener();
        // Trace.Listeners is process-global: the listener only adds, and the assertion looks for this test's marker.
        Trace.Listeners.Add(listener);
        try
        {
            var repository = await RepositoryAsync();
            var (watcher, events) = Start(await LayoutAsync(repository));
            var root = GitRoot(watcher);
            watcher.FailRestartForTest(new IOException(marker));

            watcher.TerminalErrorForTest(root);
            var afterError = await events.WaitForAsync(RepositoryChangeKind.Full);
            watcher.NotifyForTest(Path.Combine(repository, "a.txt"));
            var afterNotice = await events.WaitForAsync(RepositoryChangeKind.WorkingTree);

            Assert.Equal(RepositoryChangeKind.Full, afterError);
            Assert.Equal(RepositoryChangeKind.WorkingTree, afterNotice);
            Assert.DoesNotContain(watcher.WatchersForTest, item => item.Path == root);
            Assert.Contains(listener.Messages, message => message.Contains(marker, StringComparison.Ordinal));
        }
        finally
        {
            Trace.Listeners.Remove(listener);
        }
    }

    [Fact]
    public async Task A_terminal_watcher_error_restarts_that_root_and_asks_for_one_full_refresh()
    {
        var repository = await RepositoryAsync();
        var (watcher, events) = Start(await LayoutAsync(repository));

        watcher.TerminalErrorForTest(GitRoot(watcher));
        var afterError = await events.CollectAsync(TimeSpan.FromSeconds(1));
        var reportsAfterError = events.Count;
        await File.WriteAllTextAsync(Path.Combine(repository, "a.txt"), "edited\n");
        var afterEdit = await events.WaitForAsync(RepositoryChangeKind.WorkingTree);

        Assert.Equal((RepositoryChangeKind.Full, 1), (afterError, reportsAfterError));
        Assert.True(afterEdit.HasFlag(RepositoryChangeKind.WorkingTree), afterEdit.ToString());
    }

    [Fact]
    public async Task A_linked_worktree_watches_its_work_tree_and_the_shared_git_dir()
    {
        var repository = await RepositoryAsync();
        var linked = Path.Combine(_environment.Root, "linked");
        await _environment.GitAsync(repository, "worktree", "add", "-q", "-b", "side", linked);
        var layout = await LayoutAsync(linked);
        var (watcher, events) = Start(layout);

        await File.WriteAllTextAsync(Path.Combine(repository, "main-only.txt"), "not ours\n");
        var mainWorkTree = await events.CollectAsync(TimeSpan.FromSeconds(1));
        await _environment.GitAsync(repository, "branch", "from-main");
        var sharedRefs = await events.WaitForAsync(RepositoryChangeKind.Refs);
        await File.WriteAllTextAsync(Path.Combine(linked, "a.txt"), "edited\n");
        var ownWorkTree = await events.WaitForAsync(RepositoryChangeKind.WorkingTree);

        Assert.Equal(2, watcher.Roots.Count);
        Assert.Equal(RepositoryChangeKind.None, mainWorkTree);
        Assert.True(sharedRefs.HasFlag(RepositoryChangeKind.Refs), sharedRefs.ToString());
        Assert.True(ownWorkTree.HasFlag(RepositoryChangeKind.WorkingTree), ownWorkTree.ToString());
    }

    [Fact]
    public async Task Polling_mode_reports_git_dir_changes_and_asks_for_status()
    {
        var repository = await RepositoryAsync();
        var (watcher, events) = Start(
            await LayoutAsync(repository),
            new RepositoryWatcherOptions
            {
                Debounce = TimeSpan.FromMilliseconds(50),
                PollingInterval = TimeSpan.FromMilliseconds(200),
            },
            forcePolling: true
        );

        await _environment.GitAsync(repository, "branch", "polled");
        var kinds = await events.WaitForAsync(RepositoryChangeKind.Refs | RepositoryChangeKind.WorkingTree);

        Assert.True(watcher.UsesPolling);
        Assert.Equal(
            RepositoryChangeKind.Refs | RepositoryChangeKind.WorkingTree,
            kinds & (RepositoryChangeKind.Refs | RepositoryChangeKind.WorkingTree)
        );
    }

    // The polling fingerprint keeps every ref in one bucket, so a private ref write reads as an ordinary ref change.
    [Fact]
    public async Task Polling_mode_reports_a_private_ref_write_as_refs()
    {
        var repository = await RepositoryAsync();
        var (_, events) = Start(
            await LayoutAsync(repository),
            new RepositoryWatcherOptions
            {
                Debounce = TimeSpan.FromMilliseconds(50),
                PollingInterval = TimeSpan.FromMilliseconds(200),
                PrivateRefPrefixes = ["refs/sourced/backups/"],
            },
            forcePolling: true
        );

        await _environment.GitAsync(repository, "update-ref", "refs/sourced/backups/1", "HEAD");
        var kinds = await events.WaitForAsync(RepositoryChangeKind.Refs);

        Assert.True(kinds.HasFlag(RepositoryChangeKind.Refs), kinds.ToString());
        Assert.False(kinds.HasFlag(RepositoryChangeKind.PrivateRefs), kinds.ToString());
    }

    [Fact]
    public async Task A_throwing_handler_neither_stops_later_events_nor_starves_other_handlers()
    {
        var repository = await RepositoryAsync();
        var watcher = new RepositoryWatcher(await LayoutAsync(repository), Fast);
        _watchers.Add(watcher);
        var failing = 0;
        var healthy = 0;
        watcher.Changed += (_, _) =>
        {
            Interlocked.Increment(ref failing);
            throw new InvalidOperationException("handler failure");
        };
        watcher.Changed += (_, _) => Interlocked.Increment(ref healthy);
        watcher.Start();

        watcher.NotifyForTest(Path.Combine(repository, "a.txt"));
        await WaitUntilAsync(() => Volatile.Read(ref healthy) == 1);
        watcher.NotifyForTest(Path.Combine(repository, "a.txt"));
        await WaitUntilAsync(() => Volatile.Read(ref healthy) == 2);

        Assert.Equal((2, 2), (failing, healthy));
    }

    [Fact]
    public async Task A_start_that_fails_on_one_root_leaves_nothing_running_and_can_be_retried()
    {
        var workTree = _environment.CreateDirectory("work");
        var gitDir = Path.Combine(_environment.Root, "elsewhere", "git");
        var layout = new RepositoryLayout(workTree, gitDir, gitDir, false, false, true, ObjectFormat.Sha1, RefStorage.Files);
        var watcher = new RepositoryWatcher(layout, Fast);
        _watchers.Add(watcher);
        var events = new Events(watcher);

        Assert.ThrowsAny<ArgumentException>(watcher.Start);
        await File.WriteAllTextAsync(Path.Combine(workTree, "before.txt"), "x");
        var whileFailed = await events.CollectAsync(TimeSpan.FromSeconds(1));
        Directory.CreateDirectory(gitDir);
        watcher.Start();
        await File.WriteAllTextAsync(Path.Combine(workTree, "after.txt"), "x");
        var afterRetry = await events.WaitForAsync(RepositoryChangeKind.WorkingTree);

        Assert.Equal(RepositoryChangeKind.None, whileFailed);
        Assert.Equal(RepositoryChangeKind.WorkingTree, afterRetry);
    }

    [Fact]
    public async Task Disposing_stops_events_and_start_is_idempotent_until_then()
    {
        var repository = await RepositoryAsync();
        var (watcher, events) = Start(await LayoutAsync(repository));
        var started = watcher.WatchersForTest;

        watcher.Start();
        Assert.NotEmpty(started);
        Assert.Equal(started, watcher.WatchersForTest);
        watcher.Dispose();
        await File.WriteAllTextAsync(Path.Combine(repository, "a.txt"), "after dispose\n");

        Assert.Equal(RepositoryChangeKind.None, await events.CollectAsync(TimeSpan.FromSeconds(1)));
        Assert.Throws<ObjectDisposedException>(() => watcher.Start());
        watcher.Dispose();
    }

    [Fact]
    public async Task Options_are_validated()
    {
        var layout = await LayoutAsync(await RepositoryAsync());

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new RepositoryWatcher(layout, new RepositoryWatcherOptions { PollingInterval = TimeSpan.Zero })
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new RepositoryWatcher(layout, new RepositoryWatcherOptions { Debounce = TimeSpan.FromSeconds(-1) })
        );
        Assert.Equal(TimeSpan.FromMilliseconds(300), new RepositoryWatcherOptions().Debounce);
        Assert.Equal(TimeSpan.FromSeconds(5), new RepositoryWatcherOptions().PollingInterval);
    }

    private sealed class RecordingTraceListener : TraceListener
    {
        public ConcurrentQueue<string> Messages { get; } = new();

        public override void Write(string? message)
        {
            if (message is not null)
                Messages.Enqueue(message);
        }

        public override void WriteLine(string? message) => Write(message);
    }

    [Fact]
    public async Task A_throwing_handler_is_traced()
    {
        var marker = Guid.NewGuid().ToString("N");
        var listener = new RecordingTraceListener();
        // Trace.Listeners is process-global: the listener only adds, and the assertion looks for this test's marker.
        Trace.Listeners.Add(listener);
        try
        {
            var repository = await RepositoryAsync();
            var watcher = new RepositoryWatcher(await LayoutAsync(repository), Fast);
            _watchers.Add(watcher);
            watcher.Changed += (_, _) => throw new InvalidOperationException(marker);
            watcher.Start();

            watcher.NotifyForTest(Path.Combine(repository, "a.txt"));
            await WaitUntilAsync(() => listener.Messages.Any(message => message.Contains(marker, StringComparison.Ordinal)));

            Assert.Contains(listener.Messages, message => message.Contains(marker, StringComparison.Ordinal));
        }
        finally
        {
            Trace.Listeners.Remove(listener);
        }
    }

    [Fact]
    public async Task A_debounce_beyond_the_timer_range_is_refused()
    {
        var layout = await LayoutAsync(await RepositoryAsync());
        var largest = TimeSpan.FromMilliseconds(int.MaxValue);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new RepositoryWatcher(layout, new RepositoryWatcherOptions { Debounce = largest + TimeSpan.FromMilliseconds(1) })
        );
        using var accepted = new RepositoryWatcher(layout, new RepositoryWatcherOptions { Debounce = largest });
    }

    [Fact]
    public async Task A_second_concurrent_dispose_waits_for_a_running_report()
    {
        var repository = await RepositoryAsync();
        var watcher = new RepositoryWatcher(await LayoutAsync(repository), Fast);
        _watchers.Add(watcher);
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        watcher.Changed += (_, _) =>
        {
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(10));
        };
        watcher.Start();
        watcher.NotifyForTest(Path.Combine(repository, "a.txt"));
        Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));

        var first = Task.Run(watcher.Dispose);
        await Task.Delay(50);
        var second = Task.Run(watcher.Dispose);
        await Task.Delay(200);

        Assert.False(second.IsCompleted, "The second Dispose returned while a report was still running.");
        release.Set();
        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task A_root_that_cannot_be_recreated_is_covered_by_polling()
    {
        var repository = await RepositoryAsync();
        var (watcher, events) = Start(
            await LayoutAsync(repository),
            new RepositoryWatcherOptions
            {
                Debounce = TimeSpan.FromMilliseconds(50),
                PollingInterval = TimeSpan.FromMilliseconds(100),
            }
        );
        var root = GitRoot(watcher);
        watcher.FailRestartForTest(new IOException("no more watches"));

        watcher.TerminalErrorForTest(root);
        await events.WaitForAsync(RepositoryChangeKind.Full);
        await _environment.GitAsync(repository, "branch", "polled");
        var afterRefChange = await events.WaitForAsync(RepositoryChangeKind.Refs, TimeSpan.FromSeconds(10));

        Assert.True(afterRefChange.HasFlag(RepositoryChangeKind.Refs), afterRefChange.ToString());

        GitTestEnvironment.DeleteDirectory(repository);
        // Reading is what counts events, so anything already reported has to be drained before the quiet period.
        await events.CollectAsync(TimeSpan.FromSeconds(1));

        Assert.Equal(RepositoryChangeKind.None, await events.CollectAsync(TimeSpan.FromMilliseconds(500)));
    }

    // A fallback capture reads files exactly when a share has dropped and reads stall; a caller on the UI thread pausing
    // polling, starting a write or ending one must not wait on it.
    [Fact]
    public async Task A_held_fallback_capture_blocks_neither_the_pause_nor_a_write_nor_its_end()
    {
        var repository = await RepositoryAsync();
        var (watcher, _) = Start(await LayoutAsync(repository));
        using var capture = new HeldCapture(watcher);
        watcher.FailRestartForTest(new IOException("no more watches"));

        watcher.TerminalErrorForTest(GitRoot(watcher));
        capture.WaitEntered();
        var callers = Task.Run(() =>
        {
            watcher.PollingPaused = true;
            var write = watcher.SuppressDuringWrite();
            write.Dispose();
        });

        Assert.Same(callers, await Task.WhenAny(callers, Task.Delay(TimeSpan.FromSeconds(5))));
        Assert.False(capture.IsReleased);
    }

    // Two Starts racing a held capture leave one poll timer: the one that installs second finds the watcher started.
    [Fact]
    public async Task A_polling_start_held_in_its_capture_does_not_block_the_pause()
    {
        var clock = new ManualClock();
        var watcher = new RepositoryWatcher(await LayoutAsync(await RepositoryAsync()), Fast, forcePolling: true, clock);
        _watchers.Add(watcher);
        using var capture = new HeldCapture(watcher);

        var start = Task.Run(watcher.Start);
        capture.WaitEntered();
        var setter = Task.Run(() => watcher.PollingPaused = true);
        var unblocked = await Task.WhenAny(setter, Task.Delay(TimeSpan.FromSeconds(5)));
        var released = capture.IsReleased;
        var second = Task.Run(watcher.Start);
        await Task.WhenAny(second, Task.Delay(TimeSpan.FromSeconds(2)));
        capture.Release();
        await Task.WhenAll(start, second).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Same(setter, unblocked);
        Assert.False(released);
        Assert.Equal(1, clock.Armed);
    }

    // The back-off's release stands for the overflows it folded; the first of them came before the write, so the release
    // is no echo of it even though a later one, during the write, put WorkingTree among the write's echo kinds.
    [Fact]
    public async Task An_overflow_held_from_before_a_write_is_reported_when_released_after_it()
    {
        var clock = new ManualClock();
        var layout = await LayoutAsync(await RepositoryAsync());
        var watcher = new RepositoryWatcher(layout, Fast with { ReportFullAfterWrite = false }, forcePolling: false, clock);
        _watchers.Add(watcher);
        var reports = new ConcurrentQueue<RepositoryChangeKind>();
        watcher.Changed += (_, e) => reports.Enqueue(e.Kinds);
        watcher.Start();
        var workTree = watcher.Roots.Single(root => root.Kind == WatchRootKind.WorkTree).Path;
        watcher.OverflowForTest(workTree);
        clock.Advance(TimeSpan.FromMilliseconds(500));
        Assert.Equal([RepositoryChangeKind.WorkingTree], reports.ToArray());
        reports.Clear();

        watcher.OverflowForTest(workTree);
        clock.Advance(TimeSpan.FromMilliseconds(100));
        var write = watcher.SuppressDuringWrite();
        clock.Advance(TimeSpan.FromMilliseconds(100));
        watcher.OverflowForTest(workTree);
        clock.Advance(RepositoryWatcher.OverflowGapStart - TimeSpan.FromMilliseconds(800));
        write.Dispose();
        Assert.Empty(reports);
        clock.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(RepositoryChangeKind.WorkingTree, write.Observed);
        Assert.Equal([RepositoryChangeKind.WorkingTree], reports.ToArray());
    }

    // Holds the first snapshot capture until released; later captures pass.
    private sealed class HeldCapture : IDisposable
    {
        private readonly ManualResetEventSlim _entered = new();
        private readonly ManualResetEventSlim _released = new();
        private int _calls;

        public HeldCapture(RepositoryWatcher watcher) =>
            watcher.CaptureHookForTest = () =>
            {
                if (Interlocked.Increment(ref _calls) != 1)
                    return;
                _entered.Set();
                _released.Wait(TimeSpan.FromSeconds(30));
            };

        public bool IsReleased => _released.IsSet;

        public void WaitEntered() => Assert.True(_entered.Wait(TimeSpan.FromSeconds(10)), "no capture started");

        public void Release() => _released.Set();

        public void Dispose() => Release();
    }

    private static string GitRoot(RepositoryWatcher watcher) => watcher.Roots.Single(root => root.Kind == WatchRootKind.Git).Path;

    private static string Full(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    [Theory]
    [InlineData("ordinary")]
    [InlineData("linked")]
    [InlineData("submodule")]
    [InlineData("bare")]
    public async Task Each_layout_watches_its_work_tree_and_git_roots(string kind)
    {
        var repository = await RepositoryAsync();
        (string Path, bool IsWorkTree)[] expected;
        RepositoryLayout layout;
        switch (kind)
        {
            case "ordinary":
                layout = await LayoutAsync(repository);
                expected = [(repository, true), (Path.Combine(repository, ".git"), false)];
                break;
            case "linked":
                var linked = Path.Combine(_environment.Root, "linked");
                await _environment.GitAsync(repository, "worktree", "add", "-q", "-b", "side", linked);
                layout = await LayoutAsync(linked);
                expected = [(linked, true), (Path.Combine(repository, ".git"), false)];
                break;
            case "submodule":
                var library = await RepositoryAsync("library");
                await _environment.GitAsync(
                    repository,
                    "-c",
                    "protocol.file.allow=always",
                    "submodule",
                    "add",
                    "-q",
                    library,
                    "mod"
                );
                layout = await LayoutAsync(Path.Combine(repository, "mod"));
                expected = [(Path.Combine(repository, "mod"), true), (Path.Combine(repository, ".git", "modules", "mod"), false)];
                break;
            default:
                var bare = await _environment.InitRepositoryAsync("bare.git", "--bare");
                layout = await LayoutAsync(bare);
                expected = [(bare, false)];
                break;
        }

        var (watcher, _) = Start(layout);

        Assert.Equal(
            expected.Select(root => (Full(root.Path), root.IsWorkTree)),
            watcher.Roots.Select(root => (Full(root.Path), root.Kind == WatchRootKind.WorkTree))
        );
        Assert.Equal(watcher.Roots.Select(root => root.Path), watcher.WatchersForTest.Select(item => item.Path));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_overflow_is_reported_by_its_roots_kind(bool workTreeRoot)
    {
        var (watcher, events) = Start(await LayoutAsync(await RepositoryAsync()));
        var root = watcher.Roots.Single(item => item.Kind == (workTreeRoot ? WatchRootKind.WorkTree : WatchRootKind.Git));

        watcher.OverflowForTest(root.Path);

        Assert.Equal(
            workTreeRoot ? RepositoryChangeKind.WorkingTree : RepositoryChangeKind.Full,
            await events.CollectAsync(TimeSpan.FromSeconds(1))
        );
    }

    [Fact]
    public async Task A_git_dir_path_is_classified_by_the_git_root_only()
    {
        var repository = await RepositoryAsync();
        var (watcher, events) = Start(await LayoutAsync(repository));

        await _environment.GitAsync(repository, "update-ref", "refs/heads/x", "HEAD");
        var kinds = await events.CollectAsync(TimeSpan.FromSeconds(1));

        Assert.Equal((RepositoryChangeKind.Refs, 1), (kinds & RepositoryChangeKind.Refs, events.Count));
        Assert.True(watcher.WorkTreeGitPathsDroppedForTest > 0, "the work-tree root heard no path under .git");
        Assert.Equal(0, watcher.WorkTreeGitPathsClassifiedForTest);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_terminal_error_restarts_a_root_and_asks_for_its_kind(bool workTreeRoot)
    {
        var repository = await RepositoryAsync();
        var (watcher, events) = Start(await LayoutAsync(repository));
        var root = watcher.Roots.Single(item => item.Kind == (workTreeRoot ? WatchRootKind.WorkTree : WatchRootKind.Git));

        watcher.TerminalErrorForTest(root.Path);
        var afterError = await events.CollectAsync(TimeSpan.FromSeconds(1));
        if (workTreeRoot)
            await File.WriteAllTextAsync(Path.Combine(repository, "a.txt"), "edited\n");
        else
            await _environment.GitAsync(repository, "branch", "after-restart");
        var expectedAfter = workTreeRoot ? RepositoryChangeKind.WorkingTree : RepositoryChangeKind.Refs;
        var afterEdit = await events.WaitForAsync(expectedAfter);

        Assert.Equal(workTreeRoot ? RepositoryChangeKind.WorkingTree : RepositoryChangeKind.Full, afterError);
        Assert.True(afterEdit.HasFlag(expectedAfter), afterEdit.ToString());
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var clock = Stopwatch.StartNew();
        while (!condition() && clock.Elapsed < TimeSpan.FromSeconds(5))
            await Task.Delay(20);
    }

    private static void RaiseError(FileSystemWatcher source, Exception error)
    {
        var onError =
            typeof(FileSystemWatcher).GetMethod("OnError", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new MissingMethodException(nameof(FileSystemWatcher), "OnError");
        onError.Invoke(source, [new ErrorEventArgs(error)]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_error_the_file_system_watcher_raises_itself_is_handled_like_a_simulated_one(bool terminal)
    {
        var (watcher, events) = Start(await LayoutAsync(await RepositoryAsync()));
        var root = GitRoot(watcher);
        var before = Assert.Single(watcher.WatchersForTest, item => item.Path == root);
        Exception error = terminal ? new IOException("simulated terminal error") : new InternalBufferOverflowException();

        RaiseError(before, error);
        var kinds = await events.WaitForAsync(RepositoryChangeKind.Full);

        Assert.Equal(RepositoryChangeKind.Full, kinds);
        var after = Assert.Single(watcher.WatchersForTest, item => item.Path == root);
        Assert.Equal(!terminal, ReferenceEquals(before, after));
    }

    [Fact]
    public async Task Disposing_while_a_watcher_restarts_neither_throws_nor_reports_afterwards()
    {
        const int Rounds = 20;
        const int MaxErrors = 50;
        var layout = await LayoutAsync(await RepositoryAsync());
        var counts = new int[Rounds];
        var afterDispose = new int[Rounds];

        for (var round = 0; round < Rounds; round++)
        {
            var index = round;
            var watcher = new RepositoryWatcher(layout, Fast);
            _watchers.Add(watcher);
            watcher.Changed += (_, _) => Interlocked.Increment(ref counts[index]);
            watcher.Start();
            var root = GitRoot(watcher);
            var disposeAt = round % 8;
            Task? disposing = null;

            for (var error = 0; error < MaxErrors; error++)
            {
                if (error == disposeAt)
                    disposing = Task.Run(watcher.Dispose);
                var failed = watcher.WatchersForTest.SingleOrDefault(item => item.Path == root);
                if (failed is null)
                    break;
                try
                {
                    watcher.TerminalErrorForTest(root);
                }
                catch (Exception exception)
                    when (disposing is not null && (exception is InvalidOperationException or ObjectDisposedException))
                {
                    break;
                }
                Assert.True(
                    SpinWait.SpinUntil(() => !watcher.WatchersForTest.Contains(failed), TimeSpan.FromSeconds(5)),
                    $"round {index}: the failed watcher was neither restarted nor removed within 5 s"
                );
            }

            disposing ??= Task.Run(watcher.Dispose);
            await disposing.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Empty(watcher.WatchersForTest);
            afterDispose[index] = Volatile.Read(ref counts[index]);
        }

        await Task.Delay(400);
        for (var round = 0; round < Rounds; round++)
            Assert.Equal(afterDispose[round], Volatile.Read(ref counts[round]));
    }

    public void Dispose()
    {
        foreach (var watcher in _watchers)
            watcher.Dispose();
        _environment.Dispose();
    }
}
