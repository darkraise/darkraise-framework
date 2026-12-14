using System.Runtime.CompilerServices;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Writing;

namespace Darkraise.Tests.Git;

public sealed class GitWriteQueueTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    // The queue registry is process-wide, so every test uses its own made-up common dir.
    private static RepositoryLayout Layout(string? commonDir = null)
    {
        commonDir ??= Path.Combine(Path.GetTempPath(), "darkraise-queue-tests", Guid.NewGuid().ToString("N"), ".git");
        return new RepositoryLayout(
            Path.GetDirectoryName(commonDir),
            commonDir,
            commonDir,
            false,
            false,
            false,
            ObjectFormat.Sha1,
            RefStorage.Files
        );
    }

    [Fact]
    public void One_queue_serves_every_spelling_of_a_common_dir()
    {
        var layout = Layout();
        var trailing = Layout(layout.CommonDir + Path.DirectorySeparatorChar);
        var shouted = Layout(layout.CommonDir.ToUpperInvariant());

        Assert.Same(GitWriteQueue.For(layout), GitWriteQueue.For(trailing));
        // Windows paths ignore case; elsewhere two spellings of a path can be two repositories.
        if (OperatingSystem.IsWindows())
            Assert.Same(GitWriteQueue.For(layout), GitWriteQueue.For(shouted));
        else
            Assert.NotSame(GitWriteQueue.For(layout), GitWriteQueue.For(shouted));
        Assert.NotSame(GitWriteQueue.For(layout), GitWriteQueue.For(Layout()));
        Assert.Throws<ArgumentNullException>(() => GitWriteQueue.For(null!));
    }

    [Fact]
    public async Task A_linked_worktree_shares_the_queue_of_its_main_worktree()
    {
        using var environment = new GitTestEnvironment();
        var repository = await environment.InitRepositoryAsync("repo");
        await environment.CommitFileAsync(repository, "a.txt", "a\n", "first");
        var linked = Path.Combine(environment.Root, "linked");
        await environment.GitAsync(repository, "worktree", "add", "-q", "-b", "side", linked);

        var main = await RepositoryLocator.OpenAsync(environment.Runner, repository);
        var worktree = await RepositoryLocator.OpenAsync(environment.Runner, linked);

        Assert.Same(GitWriteQueue.For(main.Layout!), GitWriteQueue.For(worktree.Layout!));
    }

    [Fact]
    public async Task Operations_never_overlap()
    {
        var queue = GitWriteQueue.For(Layout());
        var active = 0;
        var maximum = 0;

        var runs = Enumerable
            .Range(0, 20)
            .Select(i =>
                queue.RunAsync(async token =>
                {
                    var now = Interlocked.Increment(ref active);
                    InterlockedMax(ref maximum, now);
                    await Task.Delay(5, token);
                    Interlocked.Decrement(ref active);
                    return i;
                })
            )
            .ToArray();
        var results = await Task.WhenAll(runs).WaitAsync(Wait);

        Assert.Equal(1, maximum);
        Assert.Equal(Enumerable.Range(0, 20), results);
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int current;
        while (
            (current = Volatile.Read(ref target)) < value && Interlocked.CompareExchange(ref target, value, current) != current
        ) { }
    }

    [Fact]
    public async Task Operations_start_in_the_order_they_were_queued()
    {
        var queue = GitWriteQueue.For(Layout());
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = queue.RunAsync(async _ =>
        {
            await release.Task;
            return 0;
        });
        var order = new List<int>();
        var queued = Enumerable
            .Range(1, 5)
            .Select(i =>
                queue.RunAsync(_ =>
                {
                    lock (order)
                        order.Add(i);
                    return Task.FromResult(i);
                })
            )
            .ToArray();

        release.SetResult();
        await Task.WhenAll([first, .. queued]).WaitAsync(Wait);

        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, order);
    }

    [Fact]
    public async Task A_cancelled_waiter_leaves_the_queue_without_running()
    {
        var queue = GitWriteQueue.For(Layout());
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = queue.RunAsync(async _ =>
        {
            await release.Task;
            return "first";
        });
        using var cancellation = new CancellationTokenSource();
        var ranCancelled = false;
        var cancelled = queue.RunAsync(
            _ =>
            {
                ranCancelled = true;
                return Task.FromResult("cancelled");
            },
            cancellation.Token
        );
        var third = queue.RunAsync(_ => Task.FromResult("third"));

        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.WaitAsync(Wait));
        Assert.False(third.IsCompleted);
        release.SetResult();

        Assert.Equal("first", await first.WaitAsync(Wait));
        Assert.Equal("third", await third.WaitAsync(Wait));
        Assert.False(ranCancelled);
    }

    [Fact]
    public async Task A_failing_or_cancelled_operation_frees_the_queue()
    {
        var queue = GitWriteQueue.For(Layout());
        using var cancellation = new CancellationTokenSource();

        var failing = queue.RunAsync<int>(_ => throw new InvalidOperationException("write failed"));
        var running = queue.RunAsync(
            async token =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return 1;
            },
            cancellation.Token
        );
        var next = queue.RunAsync(_ => Task.FromResult(2));
        await cancellation.CancelAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => failing.WaitAsync(Wait));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running.WaitAsync(Wait));
        Assert.Equal(2, await next.WaitAsync(Wait));
        await Assert.ThrowsAsync<ArgumentNullException>(() => queue.RunAsync<int>(null!));
    }

    [Fact]
    public async Task IsIdle_is_false_while_an_operation_runs_or_waits()
    {
        var queue = GitWriteQueue.For(Layout());
        Assert.True(queue.IsIdle);

        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSecond = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = queue.RunAsync(async _ =>
        {
            await releaseFirst.Task;
            return 1;
        });
        Assert.False(queue.IsIdle);
        var second = queue.RunAsync(async _ =>
        {
            secondStarted.SetResult();
            await releaseSecond.Task;
            return 2;
        });
        Assert.False(queue.IsIdle);

        releaseFirst.SetResult();
        await first.WaitAsync(Wait);
        await secondStarted.Task.WaitAsync(Wait);
        Assert.False(queue.IsIdle);
        releaseSecond.SetResult();
        await second.WaitAsync(Wait);
        Assert.True(queue.IsIdle);

        var releaseRunning = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = queue.RunAsync(async _ =>
        {
            await releaseRunning.Task;
            return 3;
        });
        using var cancellation = new CancellationTokenSource();
        var waiting = queue.RunAsync(_ => Task.FromResult(4), cancellation.Token);
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting.WaitAsync(Wait));
        Assert.False(queue.IsIdle);
        releaseRunning.SetResult();
        await running.WaitAsync(Wait);

        // The cancelled waiter's turn ends on a continuation of the running one's, so it may lag a moment behind.
        Assert.True(SpinWait.SpinUntil(() => queue.IsIdle, Wait));
    }

    [Fact]
    public async Task Different_repositories_write_in_parallel()
    {
        var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = 0;
        async Task<bool> WaitForTheOther(CancellationToken token)
        {
            if (Interlocked.Increment(ref started) == 2)
                both.SetResult();
            await both.Task.WaitAsync(Wait, token);
            return true;
        }

        var results = await Task.WhenAll(
            GitWriteQueue.For(Layout()).RunAsync(WaitForTheOther),
            GitWriteQueue.For(Layout()).RunAsync(WaitForTheOther)
        );

        Assert.Equal(new[] { true, true }, results);
    }

    [Fact]
    public async Task A_pending_git_run_keeps_its_owner_reachable()
    {
        using var environment = new GitTestEnvironment();
        var repository = await environment.InitRepositoryAsync("repo");
        var release = Path.Combine(environment.Root, "release");
        var runner = new GitRunner(
            environment.Runner.Git,
            new GitRunnerOptions { Isolation = environment.Runner.Options.Isolation }
        );

        var (owner, finished) = StartHolder(runner, HeldRun(repository, release));
        Collect();

        Assert.False(finished.IsCompleted);
        Assert.True(owner.IsAlive);

        await File.WriteAllTextAsync(release, string.Empty);
        await finished.WaitAsync(Wait);
        var deadline = DateTime.UtcNow + Wait;
        while (owner.IsAlive && DateTime.UtcNow < deadline)
        {
            await Task.Yield();
            Collect();
        }
        Assert.False(owner.IsAlive);
    }

    // The alias waits until the release file exists, so the run stays pending for as long as the test needs.
    private static GitInvocation HeldRun(string repository, string release) =>
        new(repository, ["-c", "alias.hold=!sh -c 'while [ ! -f \"$0\" ]; do sleep 0.05; done'", "hold", release]);

    // Not inlined, so no local of the test's frame keeps the holder, its task or its state machine.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Owner, Task Finished) StartHolder(GitRunner runner, GitInvocation run)
    {
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var holder = new Holder(runner, run);
        _ = holder.RunAsync(finished);
        return (new WeakReference(holder), finished.Task);
    }

    private static void Collect()
    {
        for (var round = 0; round < 3; round++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }

    private sealed class Holder(GitRunner runner, GitInvocation run)
    {
        public async Task RunAsync(TaskCompletionSource finished)
        {
            try
            {
                await runner.RunAsync(run);
            }
            finally
            {
                finished.SetResult();
            }
        }
    }
}
