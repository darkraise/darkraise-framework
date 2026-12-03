using Darkraise.Git.Config;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Tests.Git;

public sealed class GitConfigCacheTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();
    private readonly ConfigReadCounter _reads = new();
    private readonly GitRunner _runner;

    public GitConfigCacheTests() =>
        _runner = new GitRunner(
            _environment.Runner.Git,
            new GitRunnerOptions { Isolation = _environment.Runner.Options.Isolation, Observer = _reads }
        );

    private async Task<(string Repository, RepositoryLayout Layout)> RepositoryAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.GitAsync(repository, "config", "user.name", "First");
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(result.Success, result.Message);
        return (repository, result.Layout);
    }

    [Fact]
    public async Task Concurrent_callers_share_one_read_and_later_callers_reuse_it()
    {
        var (_, layout) = await RepositoryAsync();
        var cache = new GitConfigCache(_runner, layout);

        var first = cache.GetAsync();
        var second = cache.GetAsync();
        var snapshots = await Task.WhenAll(first, second);
        var third = await cache.GetAsync();

        Assert.Same(snapshots[0], snapshots[1]);
        Assert.Same(snapshots[0], third);
        Assert.Equal("First", third.Get("user.name"));
        Assert.Equal(1, _reads.Count);
    }

    [Fact]
    public async Task Invalidate_makes_the_next_call_read_the_config_again()
    {
        var (repository, layout) = await RepositoryAsync();
        var cache = new GitConfigCache(_runner, layout);
        var before = await cache.GetAsync();
        await _environment.GitAsync(repository, "config", "user.name", "Second");

        var stale = await cache.GetAsync();
        cache.Invalidate();
        var fresh = await cache.GetAsync();

        Assert.Same(before, stale);
        Assert.Equal("First", stale.Get("user.name"));
        Assert.Equal("Second", fresh.Get("user.name"));
        Assert.Equal(2, _reads.Count);
    }

    [Fact]
    public async Task A_cancelled_caller_does_not_cancel_the_read_other_callers_share()
    {
        var (_, layout) = await RepositoryAsync();
        var cache = new GitConfigCache(_runner, layout);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cache.GetAsync(cancelled.Token));
        var snapshot = await cache.GetAsync();

        Assert.Equal("First", snapshot.Get("user.name"));
        Assert.Equal(1, _reads.Count);
    }

    [Fact]
    public async Task A_failed_read_is_not_kept()
    {
        var (repository, layout) = await RepositoryAsync();
        var config = Path.Combine(repository, ".git", "config");
        var good = await File.ReadAllTextAsync(config);
        await File.WriteAllTextAsync(config, good + "[broken\n");
        var cache = new GitConfigCache(_runner, layout);

        await Assert.ThrowsAsync<GitCommandException>(() => cache.GetAsync());
        await File.WriteAllTextAsync(config, good);
        var snapshot = await cache.GetAsync();

        Assert.Equal("First", snapshot.Get("user.name"));
        Assert.Equal(2, _reads.Count);
    }

    [Fact]
    public async Task Invalidate_during_a_read_lets_its_waiters_finish_and_the_next_call_reads_again()
    {
        var (_, layout) = await RepositoryAsync();
        using var gate = new GatedConfigRead();
        var runner = new GitRunner(
            _environment.Runner.Git,
            new GitRunnerOptions { Isolation = _environment.Runner.Options.Isolation, Observer = gate }
        );
        var cache = new GitConfigCache(runner, layout);

        var first = cache.GetAsync();
        var sameRead = cache.GetAsync();
        await gate.FirstReadStarted.WaitAsync(TimeSpan.FromSeconds(10));
        cache.Invalidate();
        var next = cache.GetAsync();
        gate.Release();

        var snapshot = await first.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Same(snapshot, await sameRead);
        Assert.NotSame(snapshot, await next.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal(2, gate.Reads);
    }

    [Fact]
    public void The_constructor_rejects_a_missing_runner_or_layout()
    {
        var layout = new RepositoryLayout(
            null,
            "C:/r/.git",
            "C:/r/.git",
            true,
            false,
            false,
            ObjectFormat.Sha1,
            RefStorage.Files
        );

        Assert.Throws<ArgumentNullException>(() => new GitConfigCache(null!, layout));
        Assert.Throws<ArgumentNullException>(() => new GitConfigCache(_runner, null!));
    }

    public void Dispose() => _environment.Dispose();

    // Holds the first config read before git starts (OnStarted runs on the thread that starts git) until Release.
    private sealed class GatedConfigRead : IGitRunObserver, IDisposable
    {
        private readonly TaskCompletionSource _firstStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ManualResetEventSlim _release = new();
        private int _reads;

        public Task FirstReadStarted => _firstStarted.Task;

        public int Reads => Volatile.Read(ref _reads);

        public void Release() => _release.Set();

        public void OnStarted(GitRunStarted run)
        {
            if (!run.Arguments.Contains("--list"))
                return;
            if (Interlocked.Increment(ref _reads) == 1)
            {
                _firstStarted.TrySetResult();
                _release.Wait(TimeSpan.FromSeconds(30));
            }
        }

        public void OnCompleted(GitRunCompleted run) { }

        public void Dispose()
        {
            _release.Set();
            _release.Dispose();
        }
    }

    private sealed class ConfigReadCounter : IGitRunObserver
    {
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public void OnStarted(GitRunStarted run)
        {
            if (run.Arguments.Contains("--list"))
                Interlocked.Increment(ref _count);
        }

        public void OnCompleted(GitRunCompleted run) { }
    }
}
