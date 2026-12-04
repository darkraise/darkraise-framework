using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

[CollectionDefinition("M1HardeningAcceptance", DisableParallelization = true)]
public sealed class M1HardeningAcceptanceGroup;

// Acceptance tests of the M1 framework hardening spec (git execution rows), written from its Acceptance section. Runs
// are steered by a stdin stream that yields nothing until the test releases it, so git sits blocked on
// `hash-object --stdin` for as long as the test wants. The collection does not run in parallel: one test installs a
// process-wide trace listener and one changes the current directory.
[Collection("M1HardeningAcceptance")]
public sealed class M1FrameworkHardeningAcceptanceTests : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private readonly GitTestEnvironment _env = new();
    private readonly string _originalDirectory = Environment.CurrentDirectory;
    private readonly List<Held> _held = [];
    private readonly List<CancellationTokenSource> _sources = [];

    public void Dispose()
    {
        Environment.CurrentDirectory = _originalDirectory;
        foreach (var source in _sources)
            source.Cancel();
        foreach (var held in _held)
            held.Gate.Release();
        try
        {
            Task.WaitAll(_held.Select(held => (Task)held.Task).ToArray(), TimeSpan.FromSeconds(20));
        }
        catch (AggregateException) { }
        _env.Dispose();
    }

    // ---------------------------------------------------------------- helpers

    private GitRunner Runner(
        GitProcessScheduler? scheduler,
        IGitRunObserver? observer = null,
        IGitProcessContainment? containment = null
    ) =>
        new(
            _env.Runner.Git,
            new GitRunnerOptions
            {
                Isolation = new GitIsolation(_env.Home),
                Scheduler = scheduler,
                Observer = observer,
                Containment = containment,
            }
        );

    private string Dir(string name) => _env.CreateDirectory(name);

    private CancellationTokenSource NewSource()
    {
        var source = new CancellationTokenSource();
        _sources.Add(source);
        return source;
    }

    private Held Hold(
        GitRunner runner,
        string directory,
        string id,
        IReadOnlyList<string>? arguments = null,
        CancellationToken cancellationToken = default
    )
    {
        var gate = new GateStream();
        var task = runner.RunAsync(
            new GitInvocation(directory, arguments ?? ["hash-object", "--stdin"])
            {
                OperationId = id,
                StandardInputStream = gate,
            },
            cancellationToken
        );
        var held = new Held(id, gate, task);
        _held.Add(held);
        return held;
    }

    private static async Task WaitUntilAsync(Func<bool> condition, string what)
    {
        var stopwatch = Stopwatch.StartNew();
        while (!condition())
        {
            if (stopwatch.Elapsed > Patience)
                throw new TimeoutException($"Timed out waiting for: {what}");
            await Task.Delay(5);
        }
    }

    private static Task WaitForHolderAsync(GitProcessScheduler scheduler, string id) =>
        WaitUntilAsync(() => scheduler.Snapshot().Holders.Any(entry => entry.OperationId == id), $"{id} to hold a slot");

    private static Task WaitForWaiterAsync(GitProcessScheduler scheduler, string id) =>
        WaitUntilAsync(() => scheduler.Snapshot().Waiters.Any(entry => entry.OperationId == id), $"{id} to queue");

    private static string Normal(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    // ---------------------------------------------------------------- A1

    [Fact(DisplayName = "A1: a throwing trace listener does not stop the containment scope being terminated")]
    public async Task a1_a_throwing_trace_listener_still_terminates_the_scope()
    {
        var listener = new ThrowingListener();
        Trace.Listeners.Add(listener);
        var gate = new GateStream();
        GitProcess? process = null;
        try
        {
            var containment = new CountingContainment();
            var runner = Runner(null, null, containment);
            var source = NewSource();
            process = runner.Start(
                new GitInvocation(Dir("a1-process"), ["hash-object", "--stdin"]) { StandardInputStream = gate },
                source.Token
            );
            process.FailTreeKillForTest();
            source.Cancel();

            await containment.AnyTerminated.WaitAsync(TimeSpan.FromSeconds(20));

            Assert.True(listener.Calls >= 1, "the failed tree kill was never traced, so the listener was not exercised");
            Assert.True(containment.Terminations >= 1);
        }
        finally
        {
            gate.Release();
            if (process is not null)
                await process.DisposeAsync();
            Trace.Listeners.Remove(listener);
        }
    }

    // ---------------------------------------------------------------- A2

    [Fact(DisplayName = "A2: an empty working directory is the current directory when the run is prepared, everywhere")]
    public async Task a2_an_empty_working_directory_is_one_directory_for_key_launch_and_report()
    {
        var repoA = await _env.InitRepositoryAsync("dir-a");
        var repoB = await _env.InitRepositoryAsync("dir-b");
        await _env.GitAsync(repoA, "config", "test.where", "A");
        await _env.GitAsync(repoB, "config", "test.where", "B");

        var observer = new StartedObserver();
        var scheduler = new GitProcessScheduler(1, 1);
        var runner = Runner(scheduler, observer);
        var source = NewSource();

        Environment.CurrentDirectory = repoA;
        var holder = Hold(runner, repoB, "a2-holder", cancellationToken: source.Token);
        await WaitForHolderAsync(scheduler, "a2-holder");
        var queued = runner.RunAsync(
            new GitInvocation("", ["config", "--get", "test.where"]) { OperationId = "a2-queued" },
            source.Token
        );
        await WaitForWaiterAsync(scheduler, "a2-queued");

        var key = scheduler.Snapshot().Waiters.Single(entry => entry.OperationId == "a2-queued").Repository;
        Assert.Equal(Normal(repoA), Normal(key), ignoreCase: true);

        Environment.CurrentDirectory = repoB;
        holder.Gate.Release();
        var result = await queued.WaitAsync(Patience);

        Assert.Equal("A", result.OutputText.Trim());
        Assert.Equal(Normal(repoA), Normal(observer.Started["a2-queued"]), ignoreCase: true);
    }

    [Fact(DisplayName = "A2: a relative working directory is reported absolute")]
    public async Task a2_a_relative_working_directory_is_reported_absolute()
    {
        var repoA = await _env.InitRepositoryAsync("rel-a");
        await _env.GitAsync(repoA, "config", "test.where", "A");
        var observer = new StartedObserver();
        var runner = Runner(new GitProcessScheduler(), observer);

        Environment.CurrentDirectory = _env.Root;
        var result = await runner.RunAsync(
            new GitInvocation("rel-a", ["config", "--get", "test.where"]) { OperationId = "a2-relative" }
        );

        Assert.Equal("A", result.OutputText.Trim());
        var reported = observer.Started["a2-relative"];
        Assert.True(Path.IsPathRooted(reported), $"reported {reported}");
        Assert.Equal(Normal(repoA), Normal(reported), ignoreCase: true);
    }

    [Fact(DisplayName = "A2: a run with no scheduler and an empty working directory reports the current directory")]
    public async Task a2_an_empty_directory_without_a_scheduler_reports_the_current_directory()
    {
        var repoA = await _env.InitRepositoryAsync("start-a");
        await _env.GitAsync(repoA, "config", "test.where", "A");
        var observer = new StartedObserver();
        var runner = Runner(null, observer);

        Environment.CurrentDirectory = repoA;
        var result = await runner.RunAsync(new GitInvocation("", ["config", "--get", "test.where"]) { OperationId = "a2-bare" });

        Assert.Equal("A", result.OutputText.Trim());
        Assert.Equal(Normal(repoA), Normal(observer.Started["a2-bare"]), ignoreCase: true);
    }

    // ---------------------------------------------------------------- A4

    [Fact(DisplayName = "A4: a slot held on one scheduler does not admit a request made to another scheduler at once")]
    public async Task a4_in_flow_admission_does_not_cross_schedulers()
    {
        var first = new GitProcessScheduler(1, 1);
        var second = new GitProcessScheduler(1, 1);
        var source = NewSource();
        var secondRunner = Runner(second);
        var busy = Hold(secondRunner, Dir("a4-busy"), "a4-busy", cancellationToken: source.Token);
        await WaitForHolderAsync(second, "a4-busy");

        var nestedSame = new TaskCompletionSource<Held>(TaskCreationOptions.RunContinuationsAsynchronously);
        var nestedOther = new TaskCompletionSource<Held>(TaskCreationOptions.RunContinuationsAsynchronously);
        GitRunner? firstRunner = null;
        var observer = new CallbackObserver(run =>
        {
            if (run.OperationId != "a4-outer")
                return;
            // Called while the outer run's slot is the flow's: the nested requests are made inside the held run.
            nestedSame.SetResult(Hold(firstRunner!, Dir("a4-same"), "a4-same", cancellationToken: source.Token));
            nestedOther.SetResult(Hold(secondRunner, Dir("a4-other"), "a4-other", cancellationToken: source.Token));
        });
        firstRunner = Runner(first, observer);
        var outer = Hold(firstRunner, Dir("a4-outer"), "a4-outer", cancellationToken: source.Token);
        await nestedOther.Task.WaitAsync(Patience);
        await WaitForHolderAsync(first, "a4-outer");

        // The control: the same scheduler admits a nested request at once although its only slot is held.
        Assert.Contains(first.Snapshot().Holders, entry => entry.OperationId == "a4-same");

        Assert.DoesNotContain(second.Snapshot().Holders, entry => entry.OperationId == "a4-other");
        Assert.Contains(second.Snapshot().Waiters, entry => entry.OperationId == "a4-other");
        var other = await nestedOther.Task;
        Assert.False(other.Task.IsCompleted);
        _ = outer;
        _ = busy;
    }

    // ---------------------------------------------------------------- A5

    [Fact(DisplayName = "A5: a long-wait handler runs with none of the requesting flow's AsyncLocal values")]
    public async Task a5_a_long_wait_handler_sees_no_ambient_values_of_the_requester()
    {
        var clock = new ManualClock { CapturesExecutionContext = true };
        var scheduler = new GitProcessScheduler(1, 1, TimeSpan.FromSeconds(5), clock);
        var runner = Runner(scheduler);
        var source = NewSource();
        var holder = Hold(runner, Dir("a5-holder"), "a5-holder", cancellationToken: source.Token);
        await WaitForHolderAsync(scheduler, "a5-holder");

        var ambient = new AsyncLocal<string?>();
        var seenByHandler = new List<string?>();
        scheduler.LongWait += _ => seenByHandler.Add(ambient.Value);
        string? seenByControl = null;
        var controlFired = false;

        ambient.Value = "requester";
        // The control: a timer created in this flow without suppression runs under it, so the clock does capture.
        using var control = clock.CreateTimer(
            _ =>
            {
                seenByControl = ambient.Value;
                controlFired = true;
            },
            null,
            TimeSpan.FromSeconds(1),
            Timeout.InfiniteTimeSpan
        );
        var queued = Hold(runner, Dir("a5-queued"), "a5-queued", cancellationToken: source.Token);
        ambient.Value = null;
        await WaitForWaiterAsync(scheduler, "a5-queued");
        Assert.Equal(2, clock.Armed);

        clock.Advance(TimeSpan.FromSeconds(6));

        Assert.True(controlFired);
        Assert.Equal("requester", seenByControl);
        Assert.Single(seenByHandler);
        Assert.Null(seenByHandler[0]);
        _ = holder;
        _ = queued;
    }

    // ---------------------------------------------------------------- A6

    [Fact(DisplayName = "A6: a clock that throws from CreateTimer fails the request and leaves the scheduler as it was")]
    public async Task a6_a_throwing_create_timer_fails_the_request_and_leaves_nothing_behind()
    {
        var clock = new ManualClock();
        var scheduler = new GitProcessScheduler(1, 1, TimeSpan.FromSeconds(5), clock);
        var runner = Runner(scheduler);
        var source = NewSource();
        var directory = Dir("a6");
        var holder = Hold(runner, directory, "a6-holder", cancellationToken: source.Token);
        await WaitForHolderAsync(scheduler, "a6-holder");

        var failure = new InvalidOperationException("the clock cannot create a timer");
        clock.FailNextTimer(failure);
        var failing = runner.RunAsync(new GitInvocation(directory, ["--version"]) { OperationId = "a6-failing" }, source.Token);
        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => failing.WaitAsync(Patience));

        Assert.Same(failure, thrown);
        var snapshot = scheduler.Snapshot();
        Assert.Empty(snapshot.Waiters);
        Assert.Equal(["a6-holder"], snapshot.Holders.Select(entry => entry.OperationId).ToArray());
        Assert.Equal(0, clock.Armed);

        holder.Gate.Release();
        await holder.Task.WaitAsync(Patience);
        var next = await runner
            .RunAsync(new GitInvocation(directory, ["--version"]) { OperationId = "a6-next" }, source.Token)
            .WaitAsync(Patience);
        Assert.True(next.Success);
        Assert.Empty(scheduler.Snapshot().Holders);
        Assert.Empty(scheduler.Snapshot().Waiters);
    }

    // ---------------------------------------------------------------- A7

    [Fact(DisplayName = "A7: a long-wait timer is disposed after a cancel and after an admission")]
    public async Task a7_a_long_wait_timer_is_disposed_after_a_cancel_and_an_admission()
    {
        var clock = new ManualClock();
        var scheduler = new GitProcessScheduler(1, 1, TimeSpan.FromSeconds(5), clock);
        var runner = Runner(scheduler);
        var source = NewSource();
        var directory = Dir("a7");
        var holder = Hold(runner, directory, "a7-holder", cancellationToken: source.Token);
        await WaitForHolderAsync(scheduler, "a7-holder");
        Assert.Equal(0, clock.Armed);

        var cancelQueued = new CancellationTokenSource();
        var cancelled = Hold(runner, directory, "a7-cancelled", cancellationToken: cancelQueued.Token);
        await WaitForWaiterAsync(scheduler, "a7-cancelled");
        Assert.Equal(1, clock.Armed);
        await cancelQueued.CancelAsync();
        await WaitUntilAsync(() => clock.Armed == 0, "the cancelled run's timer to be disposed");
        Assert.True(cancelled.Task.IsCanceled || await IsCancelledAsync(cancelled.Task));

        var admitted = Hold(runner, directory, "a7-admitted", cancellationToken: source.Token);
        await WaitForWaiterAsync(scheduler, "a7-admitted");
        Assert.Equal(1, clock.Armed);
        holder.Gate.Release();
        await WaitForHolderAsync(scheduler, "a7-admitted");
        await WaitUntilAsync(() => clock.Armed == 0, "the admitted run's timer to be disposed");
        admitted.Gate.Release();
        Assert.True((await admitted.Task.WaitAsync(Patience)).Success);
    }

    private static async Task<bool> IsCancelledAsync(Task task)
    {
        try
        {
            await task.WaitAsync(Patience);
            return false;
        }
        catch (OperationCanceledException)
        {
            return true;
        }
    }

    // ---------------------------------------------------------------- A8

    [Fact(DisplayName = "A8: a queued run cancelled from OnStarted after its admission frees its slot for the next run")]
    public async Task a8_a_run_cancelled_from_on_started_frees_its_slot_for_the_next_queued_run()
    {
        var scheduler = new GitProcessScheduler(1, 1);
        var cancelFirst = NewSource();
        var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var observer = new CallbackObserver(run =>
        {
            if (run.OperationId == "a8-first")
            {
                firstStarted.TrySetResult();
                cancelFirst.Cancel();
            }
            else if (run.OperationId == "a8-second")
            {
                secondStarted.TrySetResult();
            }
        });
        var runner = Runner(scheduler, observer);
        var directory = Dir("a8");
        var holder = Hold(runner, directory, "a8-holder");
        await WaitForHolderAsync(scheduler, "a8-holder");
        var first = Hold(runner, directory, "a8-first", cancellationToken: cancelFirst.Token);
        await WaitForWaiterAsync(scheduler, "a8-first");
        var second = Hold(runner, directory, "a8-second");
        await WaitForWaiterAsync(scheduler, "a8-second");

        holder.Gate.Release();

        await firstStarted.Task.WaitAsync(Patience);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.Task.WaitAsync(Patience));
        await secondStarted.Task.WaitAsync(Patience);
        Assert.DoesNotContain(scheduler.Snapshot().Holders, entry => entry.OperationId == "a8-first");
        second.Gate.Release();
        Assert.True((await second.Task.WaitAsync(Patience)).Success);
        Assert.Empty(scheduler.Snapshot().Holders);
        Assert.Empty(scheduler.Snapshot().Waiters);
    }

    // ---------------------------------------------------------------- A11

    public static TheoryData<string> FlagGlobalOptions =>
        [
            "-p",
            "--paginate",
            "-P",
            "--no-pager",
            "--bare",
            "--no-replace-objects",
            "--no-lazy-fetch",
            "--no-optional-locks",
            "--no-advice",
            "--literal-pathspecs",
            "--glob-pathspecs",
            "--noglob-pathspecs",
            "--icase-pathspecs",
        ];

    [Theory(DisplayName = "A11: a command line that starts with a flag global option is labelled with its git command")]
    [MemberData(nameof(FlagGlobalOptions))]
    public async Task a11_a_flag_global_option_does_not_hide_the_command(string flag)
    {
        var clock = new ManualClock();
        var scheduler = new GitProcessScheduler(1, 1, TimeSpan.FromSeconds(5), clock);
        var runner = Runner(scheduler);
        var source = NewSource();
        var directory = Dir("a11");
        var holder = Hold(runner, directory, "a11-holder", cancellationToken: source.Token);
        await WaitForHolderAsync(scheduler, "a11-holder");
        var labels = new ConcurrentDictionary<string, string>();
        scheduler.LongWait += wait => labels[wait.Waiter.OperationId] = wait.Waiter.Command;

        var single = Hold(runner, directory, "a11-single", [flag, "hash-object", "--stdin"], source.Token);
        var doubled = Hold(runner, directory, "a11-double", ["--no-pager", flag, "hash-object", "--stdin"], source.Token);
        var mixed = Hold(
            runner,
            directory,
            "a11-mixed",
            ["-c", "core.quotepath=off", flag, "hash-object", "--stdin"],
            source.Token
        );
        await WaitForWaiterAsync(scheduler, "a11-mixed");
        clock.Advance(TimeSpan.FromSeconds(6));

        Assert.Equal("hash-object", labels["a11-single"]);
        Assert.Equal("hash-object", labels["a11-double"]);
        Assert.Equal("hash-object", labels["a11-mixed"]);
        _ = holder;
        _ = single;
        _ = doubled;
        _ = mixed;
    }

    // ---------------------------------------------------------------- A12

    [Fact(DisplayName = "A12: EP-04 A29 reports each spelling as its own row")]
    public void a12_the_working_directory_spelling_test_is_a_theory_with_a_row_per_spelling()
    {
        var suite = typeof(M1FrameworkHardeningAcceptanceTests)
            .Assembly.GetTypes()
            .Single(type => type.Name == "GitRunnerSchedulingTests");
        var spellings = suite
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(method => method.Name.StartsWith("A29", StringComparison.Ordinal) && method.Name.Contains("spelling"))
            .ToList();

        var method = Assert.Single(spellings);
        Assert.NotEmpty(method.GetParameters());
        var rows = method.GetCustomAttributes<InlineDataAttribute>().Select(row => row.Data[0]).ToList();
        Assert.True(rows.Count >= 2, $"{method.Name} has {rows.Count} row(s)");
        Assert.Equal(rows.Count, rows.Distinct().Count());
    }

    // ---------------------------------------------------------------- A13

    [Fact(DisplayName = "A13: slot acquisition behaves as the scheduling tests expect: queue, free on exit, timeout from launch")]
    public async Task a13_a_run_queues_behind_a_full_scheduler_and_runs_when_the_slot_frees()
    {
        var scheduler = new GitProcessScheduler(1, 1);
        var runner = Runner(scheduler);
        var source = NewSource();
        var directory = Dir("a13");
        var holder = Hold(runner, directory, "a13-holder", cancellationToken: source.Token);
        await WaitForHolderAsync(scheduler, "a13-holder");

        var queued = runner.RunAsync(
            new GitInvocation(directory, ["--version"]) { OperationId = "a13-queued", Timeout = TimeSpan.FromSeconds(1) },
            source.Token
        );
        await WaitForWaiterAsync(scheduler, "a13-queued");
        Assert.False(queued.IsCompleted);
        Assert.Single(scheduler.Snapshot().Holders);

        holder.Gate.Release();
        var result = await queued.WaitAsync(Patience);

        Assert.True(result.Success);
        await WaitUntilAsync(() => scheduler.Snapshot().Holders.Count == 0, "the scheduler to empty");
    }

    // ---------------------------------------------------------------- support

    private sealed record Held(string Id, GateStream Gate, Task<GitRunResult> Task);

    private sealed class GateStream : Stream
    {
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Release() => _released.TrySetResult();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await _released.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            return 0;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            _released.Task.Wait();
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

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class StartedObserver : IGitRunObserver
    {
        public ConcurrentDictionary<string, string> Started { get; } = new();

        public void OnStarted(GitRunStarted run) => Started[run.OperationId] = run.WorkingDirectory;

        public void OnCompleted(GitRunCompleted run) { }
    }

    private sealed class CallbackObserver(Action<GitRunStarted> onStarted) : IGitRunObserver
    {
        public void OnStarted(GitRunStarted run) => onStarted(run);

        public void OnCompleted(GitRunCompleted run) { }
    }

    private sealed class ThrowingListener : TraceListener
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public override void Write(string? message)
        {
            Interlocked.Increment(ref _calls);
            throw new InvalidOperationException("the trace listener failed");
        }

        public override void WriteLine(string? message) => Write(message);
    }

    private sealed class CountingContainment : IGitProcessContainment
    {
        private readonly TaskCompletionSource _terminated = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _terminations;

        public Task AnyTerminated => _terminated.Task;

        public int Terminations => Volatile.Read(ref _terminations);

        public IGitProcessScope Contain(Process process) => new Scope(this);

        private sealed class Scope(CountingContainment owner) : IGitProcessScope
        {
            public void Terminate()
            {
                Interlocked.Increment(ref owner._terminations);
                owner._terminated.TrySetResult();
            }

            public void Dispose() { }
        }
    }
}
