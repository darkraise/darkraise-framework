using System.Diagnostics;
using System.Threading.Channels;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Watching;

namespace Darkraise.Tests.Git;

// Every test waits on the file-system watcher and asserts wall-clock bounds.
[Trait("Category", "Timing")]
public sealed class RepositoryWatcherIgnoreTests : IDisposable
{
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(1);

    private readonly GitTestEnvironment _environment = new();
    private readonly List<RepositoryWatcher> _watchers = [];

    [Fact]
    public async Task Writing_into_an_ignored_directory_reports_nothing()
    {
        var (repository, layout) = await RepositoryAsync();
        var (watcher, reports) = await StartAsync(layout);
        var kept = watcher.WorkTreePathsKeptForTest;

        var build = Path.Combine(repository, "build");
        Directory.CreateDirectory(build);
        await PacedAsync(i => File.WriteAllText(Path.Combine(build, $"f{i}.o"), "a"));
        await PacedAsync(i => File.AppendAllText(Path.Combine(build, $"f{i}.o"), "b"));
        await PacedAsync(i => File.Delete(Path.Combine(build, $"f{i}.o")));

        await AssertSilentUnlessOverflowAsync(watcher, reports, kept);
    }

    [Fact]
    public async Task A_tracked_file_in_an_ignored_directory_is_heard()
    {
        var (repository, layout) = await RepositoryAsync();
        Directory.CreateDirectory(Path.Combine(repository, "build"));
        File.WriteAllText(Path.Combine(repository, "build", "kept.txt"), "a\n");
        await _environment.GitAsync(repository, "add", "-f", "build/kept.txt");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "kept");
        var (_, reports) = await StartAsync(layout);

        File.AppendAllText(Path.Combine(repository, "build", "kept.txt"), "b\n");

        Assert.True(await reports.WaitForWorkingTreeAsync(TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public async Task Ignored_logs_are_dropped_and_a_negated_one_is_heard()
    {
        var (repository, layout) = await RepositoryAsync();
        File.WriteAllText(Path.Combine(repository, "src", "a.log"), "a\n");
        File.WriteAllText(Path.Combine(repository, "src", "keep.log"), "a\n");
        var (_, reports) = await StartAsync(layout);

        File.AppendAllText(Path.Combine(repository, "src", "a.log"), "b\n");
        Assert.Equal(RepositoryChangeKind.None, await reports.CollectAsync(TimeSpan.FromSeconds(2)));
        File.AppendAllText(Path.Combine(repository, "src", "keep.log"), "b\n");

        Assert.True(await reports.WaitForWorkingTreeAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task Editing_gitignore_clears_the_cache()
    {
        var (repository, layout) = await RepositoryAsync();
        Directory.CreateDirectory(Path.Combine(repository, "build"));
        var (_, reports) = await StartAsync(layout);
        File.WriteAllText(Path.Combine(repository, "build", "x"), "a");
        Assert.Equal(RepositoryChangeKind.None, await reports.CollectAsync(TimeSpan.FromSeconds(2)));

        File.WriteAllText(Path.Combine(repository, ".gitignore"), "*.log\n!keep.log\n");
        Assert.True(await reports.WaitForWorkingTreeAsync(TimeSpan.FromSeconds(5)));
        await reports.QuietAsync(Quiet);
        File.WriteAllText(Path.Combine(repository, "build", "y"), "a");

        Assert.True(await reports.WaitForWorkingTreeAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task A_gitignore_inside_an_ignored_directory_is_dropped_and_keeps_the_cache()
    {
        var (repository, layout) = await RepositoryAsync();
        Directory.CreateDirectory(Path.Combine(repository, "build"));
        var (watcher, reports) = await StartAsync(layout);
        await KnowBuildAsync(watcher, repository);
        var filter = watcher.IgnoreFilterForTest!;
        var batches = filter.BatchesForTest;

        watcher.NotifyForTest(Path.Combine(repository, "build", ".gitignore"));
        watcher.NotifyForTest(Path.Combine(repository, "build", "x3"));
        await filter.WhenIdleForTest();

        Assert.Equal(batches, filter.BatchesForTest);
        Assert.Equal(RepositoryChangeKind.None, await reports.CollectAsync(TimeSpan.FromSeconds(1)));
    }

    [Theory]
    [InlineData("throws")]
    [InlineData("exit")]
    [InlineData("never")]
    public async Task A_failing_check_reports_the_edit_as_working_tree(string failure)
    {
        var (repository, layout) = await RepositoryAsync();
        Func<IReadOnlyList<string>, CancellationToken, Task<IReadOnlyList<bool>>> check = failure switch
        {
            "throws" => (_, _) => Task.FromException<IReadOnlyList<bool>>(new IOException("pipe broken")),
            "exit" => (_, _) =>
                Task.FromException<IReadOnlyList<bool>>(
                    new GitCommandException(new GitRunResult(["check-ignore"], 128, [], "fatal: bad", TimeSpan.Zero))
                ),
            _ => async (_, token) =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return [];
            },
        };
        var (_, reports) = await StartAsync(layout, check);

        File.AppendAllText(Path.Combine(repository, "src", "a.cs"), "b\n");

        Assert.True(await reports.WaitForWorkingTreeAsync(Debounce + TimeSpan.FromSeconds(2.5)));
    }

    [Fact]
    public async Task A_mixed_batch_with_a_submodule_and_a_link_does_not_fail()
    {
        var (repository, layout) = await RepositoryAsync();
        var library = await _environment.InitRepositoryAsync("library");
        await _environment.CommitFileAsync(library, "x.txt", "x\n", "first");
        await _environment.GitAsync(repository, "-c", "protocol.file.allow=always", "submodule", "add", "-q", library, "sub");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "submodule");
        var outside = _environment.CreateDirectory("outside");
        Assert.True(GitTestEnvironment.TryCreateDirectoryLink(Path.Combine(repository, "lnk"), outside, out var error), error);
        File.WriteAllText(Path.Combine(repository, "src", "a.log"), "a\n");
        var (watcher, reports) = await StartAsync(layout);
        var filter = watcher.IgnoreFilterForTest!;

        TouchAll(repository, watcher);
        Assert.True(await reports.WaitForWorkingTreeAsync(TimeSpan.FromSeconds(5)));
        await filter.WhenIdleForTest();
        var sent = filter.SentForTest.SelectMany(batch => batch).ToList();
        Assert.Contains("src/a.log", sent);
        Assert.DoesNotContain(sent, path => path.StartsWith("sub/", StringComparison.Ordinal));
        Assert.DoesNotContain(sent, path => path.StartsWith("lnk/", StringComparison.Ordinal));
        await reports.QuietAsync(Quiet);

        File.AppendAllText(Path.Combine(repository, "src", "a.log"), "c\n");
        Assert.Equal(RepositoryChangeKind.None, await reports.CollectAsync(TimeSpan.FromSeconds(2)));
        var batches = filter.SentForTest.Count;
        TouchAll(repository, watcher);
        await reports.QuietAsync(Quiet);

        var later = filter.SentForTest.Skip(batches).SelectMany(batch => batch).ToList();
        Assert.DoesNotContain(later, path => path.StartsWith("sub/", StringComparison.Ordinal));
        Assert.DoesNotContain(later, path => path.StartsWith("lnk/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_busy_scheduler_lane_does_not_delay_the_check()
    {
        var (repository, layout) = await RepositoryAsync();
        var lane = _environment.Runner.ForRepository(repository, () => GitPriority.Visible);
        var scheduler = _environment.Runner.Options.Scheduler!;
        var gate = new GateStream();
        var holds = new List<Task>();
        try
        {
            for (var i = 0; i < GitProcessScheduler.DefaultRepositoryLimit; i++)
            {
                var invocation = new GitInvocation(repository, ["-c", "alias.hold=!read x; true", "hold"])
                {
                    StandardInputStream = gate,
                };
                holds.Add(lane.RunAsync(invocation));
            }
            await WaitUntilAsync(() => scheduler.Snapshot().Holders.Count == GitProcessScheduler.DefaultRepositoryLimit);
            var (_, reports) = await StartAsync(layout, GitIgnoreCheck.Create(lane, layout));

            File.AppendAllText(Path.Combine(repository, "src", "a.cs"), "b\n");

            Assert.True(await reports.WaitForWorkingTreeAsync(Debounce + TimeSpan.FromSeconds(1)));
        }
        finally
        {
            gate.Release();
            await Task.WhenAll(holds);
        }
    }

    [Fact]
    public async Task Deleting_and_refilling_an_ignored_directory_reports_nothing()
    {
        var (repository, layout) = await RepositoryAsync();
        var build = Path.Combine(repository, "build");
        Directory.CreateDirectory(build);
        var (watcher, reports) = await StartAsync(layout);
        await KnowBuildAsync(watcher, repository);
        var kept = watcher.WorkTreePathsKeptForTest;

        Directory.Delete(build, recursive: true);
        Directory.CreateDirectory(build);
        await PacedAsync(i => File.WriteAllText(Path.Combine(build, $"f{i}.o"), "a"));

        await AssertSilentUnlessOverflowAsync(watcher, reports, kept);
    }

    [Theory]
    [InlineData("overflow-work-tree")]
    [InlineData("overflow-git")]
    [InlineData("restart")]
    [InlineData("host")]
    public async Task Overflow_restart_and_the_public_call_clear_the_cache(string trigger)
    {
        var (repository, layout) = await RepositoryAsync();
        Directory.CreateDirectory(Path.Combine(repository, "build"));
        var (watcher, _) = await StartAsync(layout);
        await KnowBuildAsync(watcher, repository);
        var workTree = watcher.Roots.Single(root => root.Kind == WatchRootKind.WorkTree).Path;
        var git = watcher.Roots.First(root => root.Kind == WatchRootKind.Git).Path;

        switch (trigger)
        {
            case "overflow-work-tree":
                watcher.OverflowForTest(workTree);
                break;
            case "overflow-git":
                watcher.OverflowForTest(git);
                break;
            case "restart":
                watcher.TerminalErrorForTest(workTree);
                break;
            default:
                watcher.ClearIgnoreCache();
                break;
        }

        await AssertBuildIsSentAgainAsync(watcher, repository);
    }

    [Theory]
    [InlineData("config")]
    [InlineData("index")]
    [InlineData("exclude")]
    [InlineData("polled-config")]
    public async Task Config_and_index_changes_clear_the_cache(string trigger)
    {
        var (repository, layout) = await RepositoryAsync();
        Directory.CreateDirectory(Path.Combine(repository, "build"));
        var polled = trigger == "polled-config";
        var (watcher, _) = await StartAsync(layout, forcePolling: polled);
        await KnowBuildAsync(watcher, repository);
        var snapshots = watcher.SnapshotsForTest;

        switch (trigger)
        {
            case "index":
                File.AppendAllText(Path.Combine(repository, "src", "a.cs"), "b\n");
                await _environment.GitAsync(repository, "add", "src/a.cs");
                break;
            case "exclude":
                File.AppendAllText(Path.Combine(layout.GitDir, "info", "exclude"), "*.tmp\n");
                break;
            default:
                await _environment.GitAsync(repository, "config", "x.y", "z");
                break;
        }
        if (polled)
            await WaitUntilAsync(() => watcher.SnapshotsForTest >= snapshots + 2);

        await AssertBuildIsSentAgainAsync(watcher, repository);
    }

    // Smoke test: the debouncer's tests discriminate. This one can pass unfixed when the outside edit lands after the grace
    // window.
    [Fact]
    public async Task A_path_parked_before_a_write_and_released_during_it_leaves_an_outside_edit_reported()
    {
        var (repository, layout) = await RepositoryAsync();
        var added = Path.Combine(repository, "src", "added.cs");
        File.WriteAllText(added, "a\n");
        var real = GitIgnoreCheck.Create(_environment.Runner, layout);
        var sent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (watcher, reports) = await StartAsync(
            layout,
            async (paths, token) =>
            {
                if (paths.Contains("src/added.cs"))
                {
                    sent.TrySetResult();
                    await release.Task.WaitAsync(token);
                }
                return await real(paths, token);
            }
        );
        var filter = watcher.IgnoreFilterForTest!;

        watcher.NotifyForTest(added);
        await sent.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var write = watcher.SuppressDuringWrite();
        release.TrySetResult();
        await filter.WhenIdleForTest();
        write.Dispose();
        watcher.NotifyForTest(added);
        var seen = await reports.CollectAsync(Quiet);

        Assert.Equal(RepositoryChangeKind.WorkingTree, write.Observed);
        Assert.True(seen.HasFlag(RepositoryChangeKind.WorkingTree), seen.ToString());
    }

    public void Dispose()
    {
        foreach (var watcher in _watchers)
            watcher.Dispose();
        _environment.Dispose();
    }

    private async Task<(string Repository, RepositoryLayout Layout)> RepositoryAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        File.WriteAllText(Path.Combine(repository, ".gitignore"), "build/\n*.log\n!keep.log\n");
        Directory.CreateDirectory(Path.Combine(repository, "src"));
        File.WriteAllText(Path.Combine(repository, "src", "a.cs"), "a\n");
        await _environment.GitAsync(repository, "add", "-A");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "first");
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(result.Success, result.Message);
        return (repository, result.Layout);
    }

    private async Task<(RepositoryWatcher Watcher, Reports Reports)> StartAsync(
        RepositoryLayout layout,
        Func<IReadOnlyList<string>, CancellationToken, Task<IReadOnlyList<bool>>>? check = null,
        bool forcePolling = false
    )
    {
        var options = new RepositoryWatcherOptions
        {
            Debounce = Debounce,
            PollingInterval = TimeSpan.FromMilliseconds(200),
            IgnoreCheck = check ?? GitIgnoreCheck.Create(_environment.Runner, layout),
        };
        var watcher = new RepositoryWatcher(layout, options, forcePolling);
        _watchers.Add(watcher);
        var reports = new Reports(watcher);
        watcher.Start();
        if (!forcePolling)
            await reports.QuietAsync(Quiet);
        return (watcher, reports);
    }

    // Writes go in groups of 100 with a pause between, so the 64 KiB watcher buffer is drained as they arrive.
    private static async Task PacedAsync(Action<int> write)
    {
        for (var i = 0; i < 2000; i++)
        {
            write(i);
            if (i % 100 == 99)
                await Task.Delay(20);
        }
    }

    private static async Task AssertSilentUnlessOverflowAsync(RepositoryWatcher watcher, Reports reports, int kept)
    {
        var seen = await reports.CollectAsync(TimeSpan.FromSeconds(3));
        await watcher.IgnoreFilterForTest!.WhenIdleForTest();
        Assert.Equal(kept, watcher.WorkTreePathsKeptForTest);
        // An overflow's report is unfiltered by design, so the silence check holds only without one.
        if (watcher.OverflowsForTest == 0)
            Assert.Equal(RepositoryChangeKind.None, seen);
    }

    // Caches build/ as dropped through the test seam, so the test does not wait on the file system watcher.
    private static async Task KnowBuildAsync(RepositoryWatcher watcher, string repository)
    {
        var filter = watcher.IgnoreFilterForTest!;
        watcher.NotifyForTest(Path.Combine(repository, "build", "x"));
        await filter.WhenIdleForTest();
        Assert.Contains(filter.SentForTest, batch => batch.Contains("build/"));
        var batches = filter.SentForTest.Count;
        watcher.NotifyForTest(Path.Combine(repository, "build", "x2"));
        await filter.WhenIdleForTest();
        Assert.Equal(batches, filter.SentForTest.Count);
    }

    // A clear may land on another thread a little after its trigger, so build/z<n> is offered until build/ is sent.
    private static async Task AssertBuildIsSentAgainAsync(RepositoryWatcher watcher, string repository)
    {
        var filter = watcher.IgnoreFilterForTest!;
        var batches = filter.SentForTest.Count;
        var elapsed = Stopwatch.StartNew();
        for (var n = 0; elapsed.Elapsed < TimeSpan.FromSeconds(5); n++)
        {
            watcher.NotifyForTest(Path.Combine(repository, "build", $"z{n}"));
            await filter.WhenIdleForTest();
            if (filter.SentForTest.Skip(batches).Any(batch => batch.Contains("build/")))
                return;
            await Task.Delay(50);
        }
        Assert.Fail("build/ was not sent again after the trigger.");
    }

    private static void TouchAll(string repository, RepositoryWatcher watcher)
    {
        foreach (var relative in new[] { "sub/x.txt", "lnk/y.txt", "src/a.log" })
        {
            var path = Path.Combine(repository, relative);
            File.AppendAllText(path, "t\n");
            watcher.NotifyForTest(path);
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var elapsed = Stopwatch.StartNew();
        while (!condition())
        {
            if (elapsed.Elapsed > TimeSpan.FromSeconds(10))
                Assert.Fail("Timed out waiting for the condition.");
            await Task.Delay(20);
        }
    }

    private sealed class Reports
    {
        private readonly Channel<RepositoryChangeKind> _channel = Channel.CreateUnbounded<RepositoryChangeKind>();

        public Reports(RepositoryWatcher watcher) => watcher.Changed += (_, e) => _channel.Writer.TryWrite(e.Kinds);

        public async Task<bool> WaitForWorkingTreeAsync(TimeSpan timeout)
        {
            using var cancellation = new CancellationTokenSource(timeout);
            try
            {
                while (true)
                {
                    var kinds = await _channel.Reader.ReadAsync(cancellation.Token);
                    if ((kinds & RepositoryChangeKind.WorkingTree) != 0)
                        return true;
                }
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }

        public async Task<RepositoryChangeKind> CollectAsync(TimeSpan period)
        {
            var seen = RepositoryChangeKind.None;
            using var cancellation = new CancellationTokenSource(period);
            try
            {
                while (true)
                    seen |= await _channel.Reader.ReadAsync(cancellation.Token);
            }
            catch (OperationCanceledException) { }
            return seen;
        }

        // Returns once no report has come for the quiet period, or after 10 s.
        public async Task QuietAsync(TimeSpan quiet)
        {
            var elapsed = Stopwatch.StartNew();
            while (await CollectAsync(quiet) != RepositoryChangeKind.None && elapsed.Elapsed < TimeSpan.FromSeconds(10)) { }
        }
    }

    // Blocks git's stdin until released, so a run holds its scheduler slot.
    private sealed class GateStream : Stream
    {
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Release() => _released.TrySetResult();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await _released.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            return 0;
        }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
