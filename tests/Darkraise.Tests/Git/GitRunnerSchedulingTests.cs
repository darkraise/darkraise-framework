using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;

namespace Darkraise.Tests.Git;

// Every git launch in the process waits its turn behind the others, so beside the other Git classes a test that
// needs dozens of launches in a row overruns its budget waiting to start processes, not on the scheduler under test.
[CollectionDefinition(nameof(GitRunnerSchedulingTests), DisableParallelization = true)]
public sealed class GitRunnerSchedulingCollectionDefinition { }

[Collection(nameof(GitRunnerSchedulingTests))]
public sealed class GitRunnerSchedulingTests : IDisposable
{
    private static readonly TimeSpan PollLimit = TimeSpan.FromSeconds(10);

    private readonly GitTestEnvironment _environment = new();

    public void Dispose() => _environment.Dispose();

    [Fact]
    public async Task A11_a_run_cancelled_while_queued_never_starts_and_reports_nothing()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var scheduler = new GitProcessScheduler(1, 1);
        var observer = new RecordingObserver();
        var runner = Runner(scheduler, observer);
        using var stop = new CancellationTokenSource();
        var holder = await HoldAsync(runner, repository, cancellationToken: stop.Token);
        var runs = new List<Task> { holder.Run };
        try
        {
            await WaitHoldingAsync(scheduler, holder.OperationId);
            var id = NewId("a11");
            using var cancel = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            var queued = runner.RunAsync(new GitInvocation(repository, ["--version"]) { OperationId = id }, cancel.Token);
            runs.Add(queued);
            await WaitWaitingAsync(scheduler, id);

            cancel.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued);
            Assert.False(observer.StartedOn.ContainsKey(id));
            Assert.Empty(scheduler.Snapshot().Waiters);
        }
        finally
        {
            await StopAsync(stop, runs);
        }
    }

    [Fact]
    public async Task An_invalid_invocation_fails_at_once_even_when_the_scheduler_is_full()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var scheduler = new GitProcessScheduler(1, 1);
        var observer = new RecordingObserver();
        var runner = Runner(scheduler, observer);
        using var stop = new CancellationTokenSource();
        var holder = await HoldAsync(runner, repository, cancellationToken: stop.Token);
        var runs = new List<Task> { holder.Run };
        try
        {
            await WaitHoldingAsync(scheduler, holder.OperationId);
            var id = NewId("invalid");

            var run = runner.RunAsync(
                new GitInvocation(repository, ["--version"]) { OperationId = id, ExpectedOutputBytes = -1 },
                stop.Token
            );
            runs.Add(run);

            var error = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => run.WaitAsync(TimeSpan.FromSeconds(1)));
            Assert.Equal("invocation", error.ParamName);
            Assert.False(holder.Run.IsCompleted);
            Assert.False(observer.StartedOn.ContainsKey(id));
            Assert.Empty(scheduler.Snapshot().Waiters);
        }
        finally
        {
            await StopAsync(stop, runs);
        }
    }

    [Fact]
    public async Task A13_a_timeout_counts_from_launch_not_from_the_queue()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var scheduler = new GitProcessScheduler(1, 1);
        var runner = Runner(scheduler);
        using var stop = new CancellationTokenSource();
        var holder = await HoldAsync(runner, repository, cancellationToken: stop.Token);
        var runs = new List<Task> { holder.Run };
        try
        {
            await WaitHoldingAsync(scheduler, holder.OperationId);
            var id = NewId("a13");
            var queued = runner.RunAsync(
                new GitInvocation(repository, ["--version"]) { OperationId = id, Timeout = TimeSpan.FromSeconds(1) },
                stop.Token
            );
            runs.Add(queued);
            await WaitWaitingAsync(scheduler, id);
            await Task.Delay(TimeSpan.FromSeconds(2));
            Assert.False(queued.IsCompleted);

            holder.Release();

            var result = await queued.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(result.Success);
        }
        finally
        {
            await StopAsync(stop, runs);
        }
    }

    [Fact]
    public async Task A24_a_git_that_exited_frees_its_slot_while_a_descendant_holds_stdout()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var scheduler = new GitProcessScheduler(1, 1);
        var observer = new RecordingObserver();
        var runner = Runner(scheduler, observer);
        var orphanId = NewId("a24");
        using var stop = new CancellationTokenSource();
        var orphan = runner.RunAsync(
            new GitInvocation(repository, ["-c", "alias.orphan=!sleep 10 & echo started", "orphan"]) { OperationId = orphanId },
            stop.Token
        );
        var runs = new List<Task> { orphan };
        try
        {
            await WaitUntilAsync(() => observer.StartedOn.ContainsKey(orphanId), "the orphan run to start");

            var next = runner.RunAsync(new GitInvocation(repository, ["--version"]), stop.Token);
            runs.Add(next);

            Assert.True((await next.WaitAsync(TimeSpan.FromSeconds(5))).Success);
            Assert.False(orphan.IsCompleted);
            var result = await orphan.WaitAsync(TimeSpan.FromSeconds(20));
            Assert.True(result.Success);
        }
        finally
        {
            await StopAsync(stop, runs);
        }
    }

    [Theory]
    [InlineData("launch throws")]
    [InlineData("cancelled in OnStarted")]
    public async Task A28_a_failed_launch_and_a_cancel_before_launch_free_their_slots(string row)
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var scheduler = new GitProcessScheduler(1, 1);
        using var stop = new CancellationTokenSource();
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        var failing =
            row == "launch throws"
                ? Runner(scheduler, containment: new ThrowingContainment())
                : Runner(scheduler, new CancellingObserver(cancel));

        var run = failing.RunAsync(new GitInvocation(repository, ["--version"]), cancel.Token);
        var runs = new List<Task> { run };
        try
        {
            if (row == "launch throws")
                Assert.Equal(
                    ThrowingContainment.Message,
                    (await Assert.ThrowsAsync<InvalidOperationException>(() => run)).Message
                );
            else
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
            var next = Runner(scheduler).RunAsync(new GitInvocation(repository, ["--version"]), stop.Token);
            runs.Add(next);
            Assert.True((await next.WaitAsync(TimeSpan.FromSeconds(5))).Success);
            Assert.Empty(scheduler.Snapshot().Holders);
        }
        finally
        {
            await StopAsync(stop, runs);
        }
    }

    [Theory]
    [InlineData("trailing separator")]
    [InlineData("upper case")]
    public async Task A29_working_directory_spellings_share_one_key(string spelling)
    {
        Assert.SkipWhen(spelling == "upper case" && !OperatingSystem.IsWindows(), "only Windows keys ignore case");
        var repository = await _environment.InitRepositoryAsync("r");
        var other = await _environment.InitRepositoryAsync("q");
        var scheduler = new GitProcessScheduler(2, 1);
        var runner = Runner(scheduler);
        using var stop = new CancellationTokenSource();
        var holder = await HoldAsync(runner, repository, cancellationToken: stop.Token);
        var runs = new List<Task> { holder.Run };
        try
        {
            await WaitHoldingAsync(scheduler, holder.OperationId);
            var id = NewId("a29-spelling");
            var spelled = spelling == "upper case" ? repository.ToUpperInvariant() : repository + Path.DirectorySeparatorChar;
            var waiting = runner.RunAsync(new GitInvocation(spelled, ["--version"]) { OperationId = id }, stop.Token);
            runs.Add(waiting);
            await WaitWaitingAsync(scheduler, id);

            var control = runner.RunAsync(new GitInvocation(other, ["--version"]), stop.Token);
            runs.Add(control);

            Assert.True((await control.WaitAsync(TimeSpan.FromSeconds(10))).Success);
            Assert.False(holder.Run.IsCompleted);
            holder.Release();
            Assert.True((await waiting.WaitAsync(TimeSpan.FromSeconds(10))).Success);
        }
        finally
        {
            await StopAsync(stop, runs);
        }
    }

    [Fact]
    public async Task Runs_are_admitted_at_their_resolved_priority_and_start_takes_no_slot()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var scheduler = new GitProcessScheduler(1, 1);
        var runner = Runner(scheduler);
        using var stop = new CancellationTokenSource();
        var holder = await HoldAsync(runner, repository, cancellationToken: stop.Token);
        var queued = new List<Task<GitRunResult>>();
        try
        {
            await WaitHoldingAsync(scheduler, holder.OperationId);
            var readId = NewId("read");
            var writeId = NewId("write");
            var backgroundId = NewId("background");
            var nonInteractiveId = NewId("non-interactive");
            queued.Add(runner.RunAsync(new GitInvocation(repository, ["--version"]) { OperationId = readId }, stop.Token));
            queued.Add(
                runner.RunAsync(
                    new GitInvocation(repository, ["--version"]) { OperationId = writeId, IsRead = false },
                    stop.Token
                )
            );
            using (GitProcessScheduler.Prioritize(GitPriority.Background))
                queued.Add(
                    runner.RunAsync(new GitInvocation(repository, ["--version"]) { OperationId = backgroundId }, stop.Token)
                );
            queued.Add(
                Runner(scheduler, nonInteractive: true)
                    .RunAsync(new GitInvocation(repository, ["--version"]) { OperationId = nonInteractiveId }, stop.Token)
            );
            foreach (var id in new[] { readId, writeId, backgroundId, nonInteractiveId })
                await WaitWaitingAsync(scheduler, id);

            var priorities = scheduler.Snapshot().Waiters.ToDictionary(waiter => waiter.OperationId, waiter => waiter.Priority);

            Assert.Equal(GitPriority.Visible, priorities[readId]);
            Assert.Equal(GitPriority.Interactive, priorities[writeId]);
            Assert.Equal(GitPriority.Background, priorities[backgroundId]);
            Assert.Equal(GitPriority.Background, priorities[nonInteractiveId]);
            var started = runner.Start(new GitInvocation(repository, ["--version"]), stop.Token);
            await using (started)
                Assert.True((await started.Completion.WaitAsync(TimeSpan.FromSeconds(10))).Success);
            Assert.False(holder.Run.IsCompleted);
            holder.Release();
            foreach (var run in queued)
                Assert.True((await run.WaitAsync(TimeSpan.FromSeconds(10))).Success);
        }
        finally
        {
            await StopAsync(stop, [holder.Run, .. queued]);
        }
    }

    [Fact]
    public async Task A_queued_run_launches_off_the_callers_synchronization_context()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var scheduler = new GitProcessScheduler(1, 1);
        var observer = new RecordingObserver();
        var runner = Runner(scheduler, observer);
        using var pump = new PumpThread();
        using var stop = new CancellationTokenSource();
        var runs = new List<Task>();
        try
        {
            var firstId = NewId("first");
            var first = pump.Run(() =>
                runner.RunAsync(new GitInvocation(repository, ["--version"]) { OperationId = firstId }, stop.Token)
            );
            runs.Add(first);

            Assert.True((await first.WaitAsync(TimeSpan.FromSeconds(10))).Success);
            Assert.Equal(pump.ThreadId, observer.StartedOn[firstId]);
            var holder = await HoldAsync(runner, repository, cancellationToken: stop.Token);
            runs.Add(holder.Run);
            await WaitHoldingAsync(scheduler, holder.OperationId);
            var secondId = NewId("second");
            var second = pump.Run(() =>
                runner.RunAsync(new GitInvocation(repository, ["--version"]) { OperationId = secondId }, stop.Token)
            );
            runs.Add(second);
            await WaitWaitingAsync(scheduler, secondId);

            holder.Release();

            Assert.True((await second.WaitAsync(TimeSpan.FromSeconds(10))).Success);
            Assert.NotEqual(pump.ThreadId, observer.StartedOn[secondId]);
        }
        finally
        {
            await StopAsync(stop, runs);
        }
    }

    [Fact]
    public async Task A12_a_streaming_consumer_that_runs_git_is_admitted_at_once()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var scheduler = new GitProcessScheduler(1, 1);
        var runner = Runner(scheduler);
        var prefix = NewId("a12-stream");
        var nestedId = prefix + "-nested";
        var recorder = new TraceRecorder(prefix);
        var input = new GateStream();
        var nested = new TaskCompletionSource<GitRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var output = new StringBuilder();
        using var stop = new CancellationTokenSource();
        var runs = new List<Task>();
        Trace.Listeners.Add(recorder);
        try
        {
            var outer = runner.RunStreamingAsync(
                new GitInvocation(repository, ["-c", "alias.hs=!printf start; read x; printf end", "hs"])
                {
                    OperationId = prefix + "-outer",
                    StandardInputStream = input,
                },
                chunk =>
                {
                    output.Append(Encoding.UTF8.GetString(chunk.Span));
                    if (nested.Task.IsCompleted)
                        return true;
                    try
                    {
                        nested.TrySetResult(
                            runner
                                .RunAsync(new GitInvocation(repository, ["--version"]) { OperationId = nestedId }, stop.Token)
                                .WaitAsync(TimeSpan.FromSeconds(10))
                                .GetAwaiter()
                                .GetResult()
                        );
                    }
                    catch (Exception exception)
                    {
                        nested.TrySetException(exception);
                    }
                    return true;
                },
                stop.Token
            );
            runs.Add(outer);

            var result = await nested.Task.WaitAsync(TimeSpan.FromSeconds(20));
            input.Release();

            Assert.True(result.Success);
            var key = GitProcessScheduler.NormalizeKey(repository);
            Assert.Equal(
                $"git scheduler: {nestedId} (?, {key}) asked for a slot inside an admitted run and was admitted at once",
                Assert.Single(recorder.Lines)
            );
            var outerResult = await outer.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(outerResult.Success);
            Assert.Equal("startend", output.ToString());
        }
        finally
        {
            await StopAsync(stop, runs);
            Trace.Listeners.Remove(recorder);
        }
    }

    [Fact]
    public async Task A12_eight_log_reads_that_run_git_inside_their_loops_all_finish()
    {
        const int readers = 8;
        var repository = await _environment.InitRepositoryAsync("repo");
        for (var index = 0; index < 5; index++)
            await _environment.CommitFileAsync(repository, $"f{index}.txt", $"{index}\n", $"commit {index}");
        var layout = (await RepositoryLocator.OpenAsync(_environment.Runner, repository)).Layout!;
        var scheduler = new GitProcessScheduler(2, 1);
        var runner = Runner(scheduler);
        var live = 0;
        var allLive = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stop = new CancellationTokenSource();

        async Task<List<string>> ReadAsync()
        {
            var types = new List<string>();
            await foreach (var commit in GitLog.ReadAsync(runner, layout, new LogQuery(["HEAD"]), stop.Token))
            {
                if (types.Count == 0)
                {
                    if (Interlocked.Increment(ref live) == readers)
                        allLive.TrySetResult();
                    await allLive.Task.WaitAsync(TimeSpan.FromSeconds(10));
                }
                var type = await runner.RunAsync(
                    new GitInvocation(layout.CommandDirectory, ["cat-file", "-t", commit.Sha]),
                    stop.Token
                );
                types.Add(type.OutputText.Trim());
            }
            return types;
        }

        var reads = Enumerable.Range(0, readers).Select(_ => Task.Run(ReadAsync)).ToArray();
        try
        {
            var results = await Task.WhenAll(reads).WaitAsync(TimeSpan.FromSeconds(30));

            Assert.All(results, types => Assert.Equal(Enumerable.Repeat("commit", 5), types));
        }
        finally
        {
            await StopAsync(stop, reads);
        }
    }

    [Fact]
    public async Task A29_two_worktrees_bound_to_one_common_dir_share_its_limit()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first");
        var worktree = Path.Combine(_environment.Root, "linked");
        await _environment.GitAsync(repository, "worktree", "add", "-q", worktree);
        var commonDir = (await RepositoryLocator.OpenAsync(_environment.Runner, worktree)).Layout!.CommonDir;
        var scheduler = new GitProcessScheduler(8, 1);
        var main = Runner(scheduler).ForRepository(commonDir, () => GitPriority.Visible);
        var linked = Runner(scheduler).ForRepository(commonDir + Path.DirectorySeparatorChar, () => GitPriority.Visible);
        using var stop = new CancellationTokenSource();
        var holder = await HoldAsync(main, repository, cancellationToken: stop.Token);
        var runs = new List<Task> { holder.Run };
        try
        {
            await WaitHoldingAsync(scheduler, holder.OperationId);
            var id = NewId("a29-linked");
            var queued = linked.RunAsync(new GitInvocation(worktree, ["--version"]) { OperationId = id }, stop.Token);
            runs.Add(queued);
            await WaitWaitingAsync(scheduler, id);

            var snapshot = scheduler.Snapshot();

            Assert.Equal(
                Assert.Single(snapshot.Holders, entry => entry.OperationId == holder.OperationId).Repository,
                Assert.Single(snapshot.Waiters, entry => entry.OperationId == id).Repository
            );
            holder.Release();
            Assert.True((await queued.WaitAsync(TimeSpan.FromSeconds(10))).Success);
        }
        finally
        {
            await StopAsync(stop, runs);
        }
    }

    [Fact]
    public async Task A10_a_bound_runners_reads_follow_the_lane_and_rise_on_refresh()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var scheduler = new GitProcessScheduler(8, 4);
        var plain = Runner(scheduler);
        using var stop = new CancellationTokenSource();
        var runs = new List<Task>();
        try
        {
            for (var index = 0; index < 4; index++)
            {
                var other = await _environment.InitRepositoryAsync($"background-{index}");
                var background = await HoldAsync(plain, other, priority: GitPriority.Background, cancellationToken: stop.Token);
                runs.Add(background.Run);
                await WaitHoldingAsync(scheduler, background.OperationId);
            }
            var value = GitPriority.Background;
            var lane = Runner(scheduler).ForRepository(repository, () => value);
            var readId = NewId("a10-read");
            var read = lane.RunAsync(new GitInvocation(repository, ["--version"]) { OperationId = readId }, stop.Token);
            runs.Add(read);
            await WaitWaitingAsync(scheduler, readId);
            Assert.Equal(
                GitPriority.Background,
                Assert.Single(scheduler.Snapshot().Waiters, entry => entry.OperationId == readId).Priority
            );

            value = GitPriority.Visible;
            scheduler.Refresh();

            Assert.True((await read.WaitAsync(TimeSpan.FromSeconds(10))).Success);
            var write = await HoldAsync(lane, repository, isRead: false, cancellationToken: stop.Token);
            runs.Add(write.Run);
            await WaitHoldingAsync(scheduler, write.OperationId);
            Assert.Equal(
                GitPriority.Interactive,
                Assert.Single(scheduler.Snapshot().Holders, entry => entry.OperationId == write.OperationId).Priority
            );
            await ReleaseAsync(write);
            var nonInteractive = Runner(scheduler, nonInteractive: true).ForRepository(repository, () => value);
            var quiet = await HoldAsync(nonInteractive, repository, isRead: false, cancellationToken: stop.Token);
            runs.Add(quiet.Run);
            await WaitHoldingAsync(scheduler, quiet.OperationId);
            Assert.Equal(
                GitPriority.Visible,
                Assert.Single(scheduler.Snapshot().Holders, entry => entry.OperationId == quiet.OperationId).Priority
            );
        }
        finally
        {
            await StopAsync(stop, runs);
        }
    }

    [Fact]
    public async Task A30_a_lane_that_throws_first_fails_the_run_before_it_starts()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var scheduler = new GitProcessScheduler(8, 4);
        var observer = new RecordingObserver();
        var runner = Runner(scheduler, observer).ForRepository(repository, () => throw new InvalidOperationException("lane"));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            runner.RunAsync(new GitInvocation(repository, ["--version"]))
        );

        Assert.Equal("lane", error.Message);
        Assert.Empty(observer.StartedOn);
        var snapshot = scheduler.Snapshot();
        Assert.Empty(snapshot.Holders);
        Assert.Empty(snapshot.Waiters);
    }

    [Fact]
    public void ForRepository_rejects_a_missing_key_or_function()
    {
        var runner = Runner(new GitProcessScheduler());

        Assert.Throws<ArgumentNullException>(() => runner.ForRepository(null!, () => GitPriority.Visible));
        Assert.Throws<ArgumentNullException>(() => runner.ForRepository("key", null!));
        Assert.Throws<ArgumentException>(() => runner.ForRepository("", () => GitPriority.Visible));
        Assert.Throws<ArgumentException>(() => runner.ForRepository("  ", () => GitPriority.Visible));
        var bound = runner.ForRepository("key", () => GitPriority.Visible);
        Assert.Same(runner.Git, bound.Git);
        Assert.Same(runner.Options, bound.Options);
    }

    [Fact]
    public async Task An_unscheduled_runner_takes_no_slot_from_the_shared_scheduler()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var observer = new RecordingObserver();
        var runner = Runner(scheduler: null, observer);
        using var stop = new CancellationTokenSource();
        var holder = await HoldAsync(runner, repository, operationId: NewId("unscheduled"), cancellationToken: stop.Token);
        try
        {
            await WaitUntilAsync(() => observer.StartedOn.ContainsKey(holder.OperationId), "the unscheduled run to start");

            var snapshot = GitProcessScheduler.Shared.Snapshot();

            Assert.DoesNotContain(snapshot.Holders, entry => entry.OperationId == holder.OperationId);
            Assert.DoesNotContain(snapshot.Waiters, entry => entry.OperationId == holder.OperationId);
            holder.Release();
            Assert.True((await holder.Run.WaitAsync(TimeSpan.FromSeconds(10))).Success);
        }
        finally
        {
            await StopAsync(stop, [holder.Run]);
        }
    }

    private GitRunner Runner(
        GitProcessScheduler? scheduler,
        IGitRunObserver? observer = null,
        bool nonInteractive = false,
        IGitProcessContainment? containment = null
    ) =>
        new(
            _environment.Runner.Git,
            new GitRunnerOptions
            {
                Isolation = _environment.Runner.Options.Isolation,
                Observer = observer,
                Containment = containment,
                NonInteractive = nonInteractive,
                Scheduler = scheduler,
            }
        );

    private static string NewId(string label) => $"{label}-{Guid.NewGuid():N}";

    // Returns once the run is holding or waiting, so a caller can poll for either.
    private static async Task<Holder> HoldAsync(
        GitRunner runner,
        string workingDirectory,
        bool isRead = true,
        string? operationId = null,
        GitPriority? priority = null,
        CancellationToken cancellationToken = default
    )
    {
        var id = operationId ?? NewId("holder");
        var input = new GateStream();
        var invocation = new GitInvocation(workingDirectory, ["-c", "alias.hold=!read x; true", "hold"])
        {
            IsRead = isRead,
            OperationId = id,
            StandardInputStream = input,
        };
        Task<GitRunResult> run;
        using (GitProcessScheduler.Prioritize(priority))
            run = runner.RunAsync(invocation, cancellationToken);
        var holder = new Holder(id, run, input);
        if (runner.Options.Scheduler is { } scheduler)
        {
            try
            {
                await WaitUntilAsync(
                    () =>
                    {
                        var snapshot = scheduler.Snapshot();
                        return snapshot.Holders.Any(entry => entry.OperationId == id)
                            || snapshot.Waiters.Any(entry => entry.OperationId == id);
                    },
                    $"{id} to reach the scheduler"
                );
            }
            catch
            {
                // The caller gets no holder to release, so a failed wait must end the run itself.
                input.Release();
                throw;
            }
        }
        return holder;
    }

    private static Task WaitHoldingAsync(GitProcessScheduler scheduler, string operationId) =>
        WaitUntilAsync(
            () => scheduler.Snapshot().Holders.Any(entry => entry.OperationId == operationId),
            $"{operationId} to hold a slot"
        );

    private static Task WaitWaitingAsync(GitProcessScheduler scheduler, string operationId) =>
        WaitUntilAsync(
            () => scheduler.Snapshot().Waiters.Any(entry => entry.OperationId == operationId),
            $"{operationId} to wait for a slot"
        );

    private static async Task WaitUntilAsync(Func<bool> condition, string what)
    {
        var elapsed = Stopwatch.StartNew();
        while (!condition())
        {
            if (elapsed.Elapsed > PollLimit)
                Assert.Fail($"Timed out after {PollLimit.TotalSeconds} s waiting for {what}.");
            await Task.Delay(20);
        }
    }

    private static async Task ReleaseAsync(Holder holder)
    {
        holder.Release();
        await IgnoreOutcomeAsync(holder.Run, TimeSpan.FromSeconds(20));
    }

    private static async Task StopAsync(CancellationTokenSource stop, IEnumerable<Task> runs)
    {
        await stop.CancelAsync();
        foreach (var run in runs)
            await IgnoreOutcomeAsync(run, TimeSpan.FromSeconds(20));
    }

    private static async Task IgnoreOutcomeAsync(Task task, TimeSpan limit)
    {
        try
        {
            await task.WaitAsync(limit);
        }
        catch (Exception)
        {
            // Cleanup only: the test's own assertions report the outcome.
        }
    }

    private sealed class Holder(string operationId, Task<GitRunResult> run, GateStream input)
    {
        public string OperationId { get; } = operationId;

        public Task<GitRunResult> Run { get; } = run;

        public void Release() => input.Release();
    }

    private sealed class RecordingObserver : IGitRunObserver
    {
        public ConcurrentDictionary<string, int> StartedOn { get; } = new();

        public void OnStarted(GitRunStarted run) => StartedOn[run.OperationId] = Environment.CurrentManagedThreadId;

        public void OnCompleted(GitRunCompleted run) { }
    }

    private sealed class CancellingObserver(CancellationTokenSource cancel) : IGitRunObserver
    {
        public void OnStarted(GitRunStarted run) => cancel.Cancel();

        public void OnCompleted(GitRunCompleted run) { }
    }

    private sealed class ThrowingContainment : IGitProcessContainment
    {
        public const string Message = "containment failed";

        public IGitProcessScope Contain(Process process) => throw new InvalidOperationException(Message);
    }

    // Reads wait until Release, then report end of input.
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

    private sealed class TraceRecorder(string prefix) : TraceListener
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public override void TraceEvent(
            TraceEventCache? eventCache,
            string source,
            TraceEventType eventType,
            int id,
            string? message
        ) => Record(message);

        public override void TraceEvent(
            TraceEventCache? eventCache,
            string source,
            TraceEventType eventType,
            int id,
            string? format,
            params object?[]? args
        ) => Record(args is null ? format : string.Format(System.Globalization.CultureInfo.InvariantCulture, format!, args));

        public override void Write(string? message) { }

        public override void WriteLine(string? message) { }

        private void Record(string? message)
        {
            if (message is not null && message.Contains(prefix, StringComparison.Ordinal))
                Lines.Enqueue(message);
        }
    }

    // A single-threaded synchronization context: every posted callback runs on the pump's own thread.
    private sealed class PumpThread : IDisposable
    {
        private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = new();
        private readonly Thread _thread;

        public PumpThread()
        {
            using var ready = new ManualResetEventSlim();
            _thread = new Thread(() =>
            {
                ThreadId = Environment.CurrentManagedThreadId;
                SynchronizationContext.SetSynchronizationContext(new Context(this));
                ready.Set();
                foreach (var (callback, state) in _queue.GetConsumingEnumerable())
                    callback(state);
            })
            {
                IsBackground = true,
            };
            _thread.Start();
            ready.Wait();
        }

        public int ThreadId { get; private set; }

        public Task<T> Run<T>(Func<Task<T>> work)
        {
            var started = new TaskCompletionSource<Task<T>>(TaskCreationOptions.RunContinuationsAsynchronously);
            Post(
                _ =>
                {
                    try
                    {
                        started.SetResult(work());
                    }
                    catch (Exception exception)
                    {
                        started.SetException(exception);
                    }
                },
                null
            );
            return started.Task.Unwrap();
        }

        public void Dispose()
        {
            _queue.CompleteAdding();
            _thread.Join();
            _queue.Dispose();
        }

        private void Post(SendOrPostCallback callback, object? state)
        {
            try
            {
                _queue.Add((callback, state));
            }
            catch (Exception exception) when (exception is InvalidOperationException or ObjectDisposedException)
            {
                // The pump has stopped; nothing posted after the test ends needs to run.
            }
        }

        private sealed class Context(PumpThread pump) : SynchronizationContext
        {
            public override void Post(SendOrPostCallback d, object? state) => pump.Post(d, state);

            public override void Send(SendOrPostCallback d, object? state) => throw new NotSupportedException();

            public override SynchronizationContext CreateCopy() => this;
        }
    }
}
