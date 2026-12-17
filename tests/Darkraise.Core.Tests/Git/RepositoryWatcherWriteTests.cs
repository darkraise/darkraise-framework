using System.Diagnostics;
using System.Threading.Channels;
using Darkraise.Git.Layout;
using Darkraise.Git.Watching;

namespace Darkraise.Tests.Git;

// Every test waits on the file-system watcher and asserts wall-clock bounds.
[Trait("Category", "Timing")]
public sealed class RepositoryWatcherWriteTests : IDisposable
{
    private static readonly RepositoryWatcherOptions Measured = new()
    {
        Debounce = TimeSpan.FromMilliseconds(150),
        ReportFullAfterWrite = false,
    };

    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(1);

    private readonly GitTestEnvironment _environment = new();
    private readonly List<RepositoryWatcher> _watchers = [];

    [Fact]
    public async Task A_write_observes_what_its_roots_heard()
    {
        var repository = await RepositoryAsync();
        var (watcher, reports) = Start(await LayoutAsync(repository));
        await reports.QuietAsync(Quiet);

        var write = watcher.SuppressDuringWrite();
        await File.WriteAllTextAsync(Path.Combine(repository, "a.txt"), "edited\n");
        await _environment.GitAsync(repository, "add", "a.txt");
        await Task.Delay(TimeSpan.FromSeconds(1));
        write.Dispose();

        Assert.True(write.Observed.HasFlag(RepositoryChangeKind.WorkingTree), write.Observed.ToString());
        Assert.True(write.Observed.HasFlag(RepositoryChangeKind.Index), write.Observed.ToString());
        Assert.True(write.IsWorkTreeObserved);
        Assert.Equal(RepositoryChangeKind.None, await reports.CollectAsync(TimeSpan.FromSeconds(2)));

        // Final once disposed: a later error on the work tree's root does not change the answer.
        watcher.TerminalErrorForTest(WorkTreeRoot(watcher));
        Assert.True(write.IsWorkTreeObserved);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_overflow_during_a_write_is_observed_by_its_kind(bool workTreeRoot)
    {
        var (watcher, reports) = Start(await LayoutAsync(await RepositoryAsync()));
        await reports.QuietAsync(Quiet);
        var root = watcher.Roots.Single(item => item.Kind == (workTreeRoot ? WatchRootKind.WorkTree : WatchRootKind.Git));
        // The first overflow opens the work tree's back-off gap, so the one inside the write is held, not reported.
        watcher.OverflowForTest(root.Path);
        await reports.CollectAsync(TimeSpan.FromMilliseconds(500));

        var write = watcher.SuppressDuringWrite();
        watcher.OverflowForTest(root.Path);
        write.Dispose();

        Assert.Equal(workTreeRoot ? RepositoryChangeKind.WorkingTree : RepositoryChangeKind.Full, write.Observed);
    }

    [Theory]
    [InlineData("polling")]
    [InlineData("terminal error")]
    [InlineData("never started")]
    public async Task A_polling_or_restarted_work_tree_is_not_observed(string state)
    {
        var layout = await LayoutAsync(await RepositoryAsync());
        var watcher = new RepositoryWatcher(layout, Measured, forcePolling: state == "polling");
        _watchers.Add(watcher);
        if (state != "never started")
            watcher.Start();

        var write = watcher.SuppressDuringWrite();
        if (state == "terminal error")
        {
            var root = WorkTreeRoot(watcher);
            var failed = watcher.WatchersForTest.Single(item => item.Path == root);
            watcher.TerminalErrorForTest(root);
            await WaitUntilAsync(() => watcher.WatchersForTest.Any(item => item.Path == root && item != failed));
            Assert.Contains(watcher.WatchersForTest, item => item.Path == root && item != failed);
        }
        write.Dispose();

        Assert.False(write.IsWorkTreeObserved);
    }

    [Fact]
    public async Task A_bare_repository_is_always_observed()
    {
        var bare = await _environment.InitRepositoryAsync("bare.git", "--bare");
        var (watcher, _) = Start(await LayoutAsync(bare));

        var write = watcher.SuppressDuringWrite();
        write.Dispose();

        Assert.True(write.IsWorkTreeObserved);
    }

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    private async Task<string> RepositoryAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first");
        return repository;
    }

    private (RepositoryWatcher Watcher, Reports Reports) Start(RepositoryLayout layout)
    {
        var watcher = new RepositoryWatcher(layout, Measured);
        _watchers.Add(watcher);
        var reports = new Reports(watcher);
        watcher.Start();
        return (watcher, reports);
    }

    private static string WorkTreeRoot(RepositoryWatcher watcher) =>
        watcher.Roots.Single(root => root.Kind == WatchRootKind.WorkTree).Path;

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var clock = Stopwatch.StartNew();
        while (!condition() && clock.Elapsed < TimeSpan.FromSeconds(5))
            await Task.Delay(20);
    }

    private sealed class Reports
    {
        private readonly Channel<RepositoryChangeKind> _channel = Channel.CreateUnbounded<RepositoryChangeKind>();

        public Reports(RepositoryWatcher watcher) => watcher.Changed += (_, e) => _channel.Writer.TryWrite(e.Kinds);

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

        public async Task QuietAsync(TimeSpan quiet)
        {
            var elapsed = Stopwatch.StartNew();
            while (await CollectAsync(quiet) != RepositoryChangeKind.None && elapsed.Elapsed < TimeSpan.FromSeconds(10)) { }
        }
    }

    public void Dispose()
    {
        foreach (var watcher in _watchers)
            watcher.Dispose();
        _environment.Dispose();
    }
}
