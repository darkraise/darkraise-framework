using System.Runtime.CompilerServices;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Writing;

namespace Darkraise.Tests.Git;

// Acceptance tests of the EP-09 write-queue statements (A20a, A20-A22), written from the spec's acceptance text. The
// running operation is a real `git commit` held open by a pre-commit hook that waits for a file the test creates, so the
// only references to the objects under test are the ones a pending git run keeps.
public sealed class Ep09BoundedBackgroundWorkAcceptanceTests : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    private readonly GitTestEnvironment _environment = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _environment.Dispose();

    // A repository with one staged change whose commit waits in its pre-commit hook until Release.
    private sealed class HeldCommit(string repository, string started, string release, GitRunner runner)
    {
        public GitRunner Runner { get; } = runner;

        public string Repository { get; } = repository;

        public GitInvocation Invocation => new(Repository, ["commit", "-q", "-m", "held"]) { IsRead = false };

        public async Task StartedAsync()
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(Token);
            limit.CancelAfter(Patience);
            while (!File.Exists(started))
                await Task.Delay(20, limit.Token);
        }

        public void Release() => File.WriteAllText(release, "go");
    }

    private async Task<HeldCommit> HeldAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first");
        await File.WriteAllTextAsync(Path.Combine(repository, "b.txt"), "b\n", Token);
        await _environment.GitAsync(repository, "add", "b.txt");
        var started = Path.Combine(_environment.Root, "hook-started").Replace('\\', '/');
        var release = Path.Combine(_environment.Root, "hook-release").Replace('\\', '/');
        GitTestEnvironment.WriteExecutableScript(
            Path.Combine(repository, ".git", "hooks", "pre-commit"),
            $"#!/bin/sh\n: > '{started}'\nwhile [ ! -f '{release}' ]; do sleep 0.05; done\nexit 0\n"
        );
        return new HeldCommit(repository, started, release, _environment.Runner);
    }

    private static void Collect()
    {
        for (var pass = 0; pass < 3; pass++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }

    private sealed class Owner
    {
        public bool Finished;

        public async Task<bool> RunAsync(GitRunner runner, GitInvocation run)
        {
            var result = await runner.RunAsync(run, CancellationToken.None);
            Finished = true;
            return result.Success;
        }
    }

    // Not inlined, so the only reference to the owner left in the caller's frame is the weak one.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Owner, Task<bool> Run) StartOwner(GitRunner runner, GitInvocation run)
    {
        var owner = new Owner();
        var running = owner.RunAsync(runner, run);
        return (new WeakReference(owner), running);
    }

    [Fact]
    public async Task A20a_an_object_reachable_only_through_its_pending_instance_async_method_survives_collections_and_is_collected_after()
    {
        var held = await HeldAsync();
        var (owner, running) = StartOwner(held.Runner, held.Invocation);
        await held.StartedAsync();

        Collect();
        var aliveWhilePending = owner.IsAlive;
        held.Release();
        var succeeded = await running.WaitAsync(Patience, Token);
        Collect();

        // The runner's process bookkeeping lets go of the run a moment after it completes, so collect until it has.
        var deadline = DateTime.UtcNow + Patience;
        while (owner.IsAlive && DateTime.UtcNow < deadline)
        {
            await Task.Delay(100, Token);
            Collect();
        }

        Assert.True(aliveWhilePending);
        Assert.True(succeeded);
        Assert.False(owner.IsAlive);
    }

    // The queue is obtained and the operation started here; the caller keeps a weak reference to the queue and the task.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference<GitWriteQueue> Queue, Task<bool> Run) StartRunning(
        RepositoryLayout layout,
        GitRunner runner,
        GitInvocation run,
        List<string> order
    )
    {
        var queue = GitWriteQueue.For(layout);
        var running = queue.RunAsync(async token =>
        {
            var result = await runner.RunAsync(run, token);
            lock (order)
                order.Add("first ended");
            return result.Success;
        });
        return (new WeakReference<GitWriteQueue>(queue), running);
    }

    [Fact]
    public async Task A20_a_queue_referenced_only_by_a_running_operation_is_not_replaced()
    {
        var held = await HeldAsync();
        var layout = (await RepositoryLocator.OpenAsync(held.Runner, held.Repository, Token)).Layout!;
        var order = new List<string>();
        var (weak, first) = StartRunning(layout, held.Runner, held.Invocation, order);
        await held.StartedAsync();

        Collect();
        var survived = weak.TryGetTarget(out var original);
        var again = GitWriteQueue.For(layout);
        var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = again.RunAsync(_ =>
        {
            lock (order)
                order.Add("second started");
            secondStarted.SetResult();
            return Task.FromResult(true);
        });
        var startedWhileRunning =
            await Task.WhenAny(secondStarted.Task, Task.Delay(TimeSpan.FromMilliseconds(500), Token)) == secondStarted.Task;
        held.Release();
        await Task.WhenAll(first, second).WaitAsync(Patience, Token);

        Assert.True(survived);
        Assert.Same(original, again);
        Assert.False(startedWhileRunning);
        Assert.Equal(["first ended", "second started"], order);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<GitWriteQueue> QueueOf(RepositoryLayout layout) => new(GitWriteQueue.For(layout));

    [Fact]
    public void A21_once_every_holder_of_a_queue_is_gone_the_next_for_on_another_repository_leaves_no_entry_for_it()
    {
        var x = Layout();
        var y = Layout();
        var weak = QueueOf(x);
        var held = GitWriteQueue.For(y);
        Assert.True(GitWriteQueue.HasEntry(x));

        Collect();
        var other = GitWriteQueue.For(Layout());

        Assert.False(weak.TryGetTarget(out _));
        Assert.False(GitWriteQueue.HasEntry(x));
        Assert.True(GitWriteQueue.HasEntry(y));
        Assert.Same(held, GitWriteQueue.For(y));
        GC.KeepAlive(other);
    }

    // The registry is process-wide, so every test uses its own made-up common dir.
    private static RepositoryLayout Layout(string? commonDir = null)
    {
        commonDir ??= Path.Combine(Path.GetTempPath(), "darkraise-ep09-qa", Guid.NewGuid().ToString("N"), ".git");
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
    public async Task A22_there_is_one_queue_per_common_dir_worktrees_share_it_and_the_case_rule_holds()
    {
        var layout = Layout();
        var queue = GitWriteQueue.For(layout);
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first");
        var linked = Path.Combine(_environment.Root, "linked");
        await _environment.GitAsync(repository, "worktree", "add", "-q", "-b", "side", linked);
        var main = await RepositoryLocator.OpenAsync(_environment.Runner, repository, Token);
        var worktree = await RepositoryLocator.OpenAsync(_environment.Runner, linked, Token);

        Assert.Same(queue, GitWriteQueue.For(Layout(layout.CommonDir + Path.DirectorySeparatorChar)));
        Assert.NotSame(queue, GitWriteQueue.For(Layout()));
        Assert.Same(GitWriteQueue.For(main.Layout!), GitWriteQueue.For(worktree.Layout!));
        var upper = GitWriteQueue.For(Layout(layout.CommonDir.ToUpperInvariant()));
        if (OperatingSystem.IsWindows())
            Assert.Same(queue, upper);
        else
            Assert.NotSame(queue, upper);
    }
}
