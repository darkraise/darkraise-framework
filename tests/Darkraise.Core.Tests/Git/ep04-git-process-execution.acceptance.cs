using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;
using Darkraise.Git.Staging;

namespace Darkraise.Tests.Git;

[CollectionDefinition("Ep04Acceptance", DisableParallelization = true)]
public sealed class Ep04AcceptanceGroup;

// Acceptance tests of the EP-04 spec (git process execution), written from its Acceptance section. A run's lifetime is
// steered by a stdin stream that yields nothing until the test releases it, so git sits blocked on `hash-object --stdin`
// for exactly as long as the test wants and the scheduler is observed through its public Snapshot and the gate streams.
[Collection("Ep04Acceptance")]
public sealed class Ep04GitProcessExecutionAcceptanceTests : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "darkraise-ep04-qa", Guid.NewGuid().ToString("N"));
    private readonly string _home;
    private readonly GitExecutable _git;
    private readonly Tracker _tracker = new();
    private readonly List<Held> _held = [];
    private readonly List<CancellationTokenSource> _sources = [];

    public Ep04GitProcessExecutionAcceptanceTests()
    {
        _home = Path.Combine(_root, "home");
        Directory.CreateDirectory(_home);
        File.WriteAllText(Path.Combine(_home, ".gitconfig"), string.Empty);
        _git =
            GitExecutable.ResolveAsync().GetAwaiter().GetResult()
            ?? throw new InvalidOperationException("git is required to run these tests.");
    }

    public void Dispose()
    {
        foreach (var source in _sources)
            source.Cancel();
        foreach (var held in _held)
            held.Release();
        try
        {
            Task.WaitAll(_held.Select(held => (Task)held.Task).ToArray(), TimeSpan.FromSeconds(20));
        }
        catch (AggregateException) { }
        GitTestEnvironment.DeleteDirectory(_root);
    }

    // ---------------------------------------------------------------- helpers

    private GitRunner Runner(
        GitProcessScheduler? scheduler,
        IGitRunObserver? observer = null,
        bool nonInteractive = false,
        IGitProcessContainment? containment = null
    ) =>
        new(
            _git,
            new GitRunnerOptions
            {
                Isolation = new GitIsolation(_home),
                Scheduler = scheduler,
                Observer = observer,
                NonInteractive = nonInteractive,
                Containment = containment,
            }
        );

    private string Dir(string name)
    {
        var path = Path.Combine(_root, name);
        Directory.CreateDirectory(path);
        return path;
    }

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
        Func<IDisposable>? scope = null,
        bool read = true,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default
    )
    {
        var gate = new Gate(_tracker, id);
        IDisposable? ambient = scope?.Invoke();
        Task<GitRunResult> task;
        try
        {
            task = runner.RunAsync(
                new GitInvocation(directory, ["hash-object", "--stdin"])
                {
                    OperationId = id,
                    IsRead = read,
                    StandardInputStream = gate,
                    Timeout = timeout,
                },
                cancellationToken
            );
        }
        finally
        {
            ambient?.Dispose();
        }
        var held = new Held(id, gate, task);
        _held.Add(held);
        return held;
    }

    private static async Task WaitUntilAsync(Func<bool> condition, string what, TimeSpan? limit = null)
    {
        var stopwatch = Stopwatch.StartNew();
        while (!condition())
        {
            if (stopwatch.Elapsed > (limit ?? Patience))
                throw new TimeoutException($"Timed out waiting for: {what}");
            await Task.Delay(5);
        }
    }

    private static bool IsHolder(GitProcessScheduler scheduler, string id) =>
        scheduler.Snapshot().Holders.Any(entry => entry.OperationId == id);

    private static bool IsWaiter(GitProcessScheduler scheduler, string id) =>
        scheduler.Snapshot().Waiters.Any(entry => entry.OperationId == id);

    private static Task WaitForWaiterAsync(GitProcessScheduler scheduler, string id) =>
        WaitUntilAsync(() => IsWaiter(scheduler, id), $"{id} to queue");

    private static Task WaitForHolderAsync(GitProcessScheduler scheduler, string id) =>
        WaitUntilAsync(() => IsHolder(scheduler, id), $"{id} to hold a slot");

    private static async Task AssertStaysAsync(Func<bool> condition, string what, int milliseconds = 400)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.ElapsedMilliseconds < milliseconds)
        {
            Assert.True(condition(), what);
            await Task.Delay(5);
        }
    }

    private static async Task RunToCompletionAsync(params Held[] runs)
    {
        foreach (var run in runs)
            run.Release();
        foreach (var run in runs)
        {
            var result = await run.Task.WaitAsync(Patience);
            Assert.True(result.Success, result.StandardError);
        }
    }

    private async Task<string> InitRepositoryAsync(string name)
    {
        var path = Dir(name);
        var runner = Runner(scheduler: null);
        var init = await runner.RunAsync(new GitInvocation(path, ["init", "-q"]) { IsRead = false });
        Assert.True(init.Success, init.StandardError);
        return path;
    }

    private static async Task<GitRunResult> GitAsync(GitRunner runner, string directory, params string[] arguments)
    {
        var result = await runner.RunAsync(new GitInvocation(directory, arguments) { IsRead = false });
        Assert.True(result.Success, $"git {string.Join(' ', arguments)}: {result.StandardError}");
        return result;
    }

    private async Task<string> WriteBlobAsync(string repository, byte[] content)
    {
        var runner = Runner(scheduler: null);
        var result = await runner.RunAsync(
            new GitInvocation(repository, ["hash-object", "-w", "--stdin"]) { IsRead = false, StandardInput = content }
        );
        Assert.True(result.Success, result.StandardError);
        return result.OutputText.Trim();
    }

    private static byte[] Patterned(int length)
    {
        var bytes = new byte[length];
        for (var index = 0; index < length; index++)
            bytes[index] = (byte)(index % 251);
        return bytes;
    }

    private sealed class Tracker
    {
        private readonly object _gate = new();
        private int _active;

        public int Active
        {
            get
            {
                lock (_gate)
                    return _active;
            }
        }

        public int Peak { get; private set; }

        public List<string> EnteredOrder { get; } = [];

        public void Enter(string id)
        {
            lock (_gate)
            {
                _active++;
                Peak = Math.Max(Peak, _active);
                EnteredOrder.Add(id);
            }
        }

        public void Leave()
        {
            lock (_gate)
                _active--;
        }

        public string[] Order()
        {
            lock (_gate)
                return [.. EnteredOrder];
        }
    }

    // A stdin source that yields one line, then nothing until Release, then reports end of input.
    private sealed class LineThenGate(string line) : Stream
    {
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private byte[]? _pending = Encoding.UTF8.GetBytes(line);

        public void Release() => _release.TrySetResult();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref _pending, null) is { } bytes)
            {
                bytes.CopyTo(buffer);
                return bytes.Length;
            }
            await _release.Task.WaitAsync(cancellationToken);
            return 0;
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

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

    // A stdin source that yields nothing until Release, then reports end of input. Entering marks the run as launched.
    private sealed class Gate(Tracker tracker, string id) : Stream
    {
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly object _gate = new();
        private bool _counted;
        private bool _released;

        public bool IsEntered => _entered.Task.IsCompleted;

        public bool IsReleased
        {
            get
            {
                lock (_gate)
                    return _released;
            }
        }

        public void Release()
        {
            lock (_gate)
            {
                if (_released)
                    return;
                _released = true;
                if (_counted)
                    tracker.Leave();
            }
            _release.TrySetResult();
        }

        private void Enter()
        {
            lock (_gate)
            {
                if (_counted)
                    return;
                _counted = true;
                if (!_released)
                    tracker.Enter(id);
                else
                    _counted = false;
            }
            _entered.TrySetResult();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Enter();
            await _release.Task.WaitAsync(cancellationToken);
            return 0;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            Enter();
            _release.Task.Wait();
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

    private sealed class Held(string id, Gate gate, Task<GitRunResult> task)
    {
        public string Id { get; } = id;

        public Task<GitRunResult> Task { get; } = task;

        public bool IsEntered => gate.IsEntered;

        public void Release() => gate.Release();
    }

    private sealed class Observer : IGitRunObserver
    {
        public ConcurrentQueue<string> Started { get; } = new();

        public ConcurrentQueue<string> Completed { get; } = new();

        public void OnStarted(GitRunStarted run) => Started.Enqueue(run.OperationId);

        public void OnCompleted(GitRunCompleted run) => Completed.Enqueue(run.OperationId);
    }

    private sealed class WarningListener : TraceListener
    {
        private readonly ConcurrentQueue<string> _warnings = new();

        public string[] Warnings => [.. _warnings];

        public override void Write(string? message) { }

        public override void WriteLine(string? message) { }

        public override void TraceEvent(
            TraceEventCache? eventCache,
            string source,
            TraceEventType eventType,
            int id,
            string? message
        )
        {
            if (eventType == TraceEventType.Warning)
                _warnings.Enqueue(message ?? "");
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
                _warnings.Enqueue(
                    args is { Length: > 0 } && format is not null
                        ? string.Format(System.Globalization.CultureInfo.InvariantCulture, format, args)
                        : format ?? ""
                );
        }
    }

    private sealed class Scopes : IDisposable
    {
        private readonly List<IDisposable> _scopes = [];

        public Scopes(params GitPriority?[] nested)
        {
            foreach (var priority in nested)
                _scopes.Add(GitProcessScheduler.Prioritize(priority));
        }

        public void Dispose()
        {
            for (var index = _scopes.Count - 1; index >= 0; index--)
                _scopes[index].Dispose();
        }
    }

    // ---------------------------------------------------------------- A5, A6: limits

    [Fact(DisplayName = "A5: twelve runs on one repository never exceed the repository limit of 4 and all finish")]
    public async Task a5_repository_limit_holds_for_twelve_runs()
    {
        var scheduler = new GitProcessScheduler(globalLimit: 16, repositoryLimit: 4);
        var observer = new Observer();
        var runner = Runner(scheduler, observer);
        var directory = Dir("repo");

        var runs = Enumerable.Range(1, 12).Select(index => Hold(runner, directory, $"QA5-{index}")).ToList();

        await WaitUntilAsync(() => _tracker.Active == 4, "four runs to be admitted");
        await AssertStaysAsync(() => _tracker.Active == 4 && scheduler.Snapshot().Holders.Count == 4, "exactly 4 admitted");
        Assert.Equal(8, scheduler.Snapshot().Waiters.Count);

        var peakHolders = 0;
        var pending = runs.ToList();
        var stopwatch = Stopwatch.StartNew();
        while (pending.Count > 0)
        {
            Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(60), "the twelve runs did not finish");
            peakHolders = Math.Max(peakHolders, scheduler.Snapshot().Holders.Count);
            var next = pending.FirstOrDefault(run => run.IsEntered);
            if (next is null)
            {
                await Task.Delay(2);
                continue;
            }
            pending.Remove(next);
            next.Release();
            await Task.Delay(10);
        }

        foreach (var run in runs)
            Assert.True((await run.Task.WaitAsync(Patience)).Success);
        Assert.True(_tracker.Peak <= 4, $"peak of simultaneously admitted runs was {_tracker.Peak}");
        Assert.True(peakHolders <= 4, $"snapshot showed {peakHolders} holders");
        Assert.Equal(12, observer.Started.Count);
    }

    [Fact(DisplayName = "A6: runs on three repositories never have more than 8 admitted at once")]
    public async Task a6_global_limit_holds_across_repositories()
    {
        var scheduler = new GitProcessScheduler(globalLimit: 8, repositoryLimit: 4);
        var runner = Runner(scheduler);
        var directories = new[] { Dir("r1"), Dir("r2"), Dir("r3") };

        var runs = new List<Held>();
        for (var repo = 0; repo < directories.Length; repo++)
        {
            for (var index = 0; index < 5; index++)
                runs.Add(Hold(runner, directories[repo], $"QA6-{repo}-{index}"));
        }

        await WaitUntilAsync(() => _tracker.Active == 8, "eight runs to be admitted");
        await AssertStaysAsync(() => _tracker.Active == 8 && scheduler.Snapshot().Holders.Count == 8, "exactly 8 admitted");

        var pending = runs.ToList();
        var peakHolders = 0;
        var stopwatch = Stopwatch.StartNew();
        while (pending.Count > 0)
        {
            Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(60), "the runs did not finish");
            peakHolders = Math.Max(peakHolders, scheduler.Snapshot().Holders.Count);
            var next = pending.FirstOrDefault(run => run.IsEntered);
            if (next is null)
            {
                await Task.Delay(2);
                continue;
            }
            pending.Remove(next);
            next.Release();
            await Task.Delay(10);
        }

        foreach (var run in runs)
            Assert.True((await run.Task.WaitAsync(Patience)).Success);
        Assert.Equal(8, _tracker.Peak);
        Assert.True(peakHolders <= 8, $"snapshot showed {peakHolders} holders");
    }

    // ---------------------------------------------------------------- A7, A8, A9, A23: order and priorities

    [Fact(DisplayName = "A7: a freed slot goes to Interactive, then Visible, then Background; one priority keeps arrival order")]
    public async Task a7_waiters_are_admitted_by_priority_then_arrival()
    {
        var scheduler = new GitProcessScheduler(globalLimit: 1, repositoryLimit: 1);
        var runner = Runner(scheduler);
        var directory = Dir("repo");
        var holder = Hold(runner, directory, "QA7-H");
        await WaitForHolderAsync(scheduler, "QA7-H");
        // Holding the slot precedes git's first read of its input; a gate released before that read records no entry.
        await WaitUntilAsync(() => holder.IsEntered, "QA7-H's git to read its input");

        var queued = new List<Held>();
        foreach (
            var (id, priority) in new (string, GitPriority)[]
            {
                ("QA7-B1", GitPriority.Background),
                ("QA7-V1", GitPriority.Visible),
                ("QA7-I1", GitPriority.Interactive),
                ("QA7-B2", GitPriority.Background),
                ("QA7-V2", GitPriority.Visible),
                ("QA7-I2", GitPriority.Interactive),
            }
        )
        {
            queued.Add(Hold(runner, directory, id, () => new Scopes(priority)));
            await WaitForWaiterAsync(scheduler, id);
        }

        holder.Release();
        foreach (var expected in new[] { "QA7-I1", "QA7-I2", "QA7-V1", "QA7-V2", "QA7-B1", "QA7-B2" })
        {
            await WaitUntilAsync(() => _tracker.Order().Contains(expected), $"{expected} to be admitted");
            Assert.Equal(expected, _tracker.Order().Last());
            queued.Single(run => run.Id == expected).Release();
        }

        Assert.Equal(new[] { "QA7-H", "QA7-I1", "QA7-I2", "QA7-V1", "QA7-V2", "QA7-B1", "QA7-B2" }, _tracker.Order());
        await RunToCompletionAsync([holder, .. queued]);
    }

    [Fact(DisplayName = "A8: a Background run waits at the Background half-limit; foreground holders do not count")]
    public async Task a8_background_half_limit()
    {
        // Per repository: 2 of 4.
        var scheduler = new GitProcessScheduler(globalLimit: 8, repositoryLimit: 4);
        var runner = Runner(scheduler);
        var repository = Dir("repo-a");
        Func<IDisposable> background = () => new Scopes(GitPriority.Background);
        Func<IDisposable> visible = () => new Scopes(GitPriority.Visible);

        var bg1 = Hold(runner, repository, "QA8-bg1", background);
        var bg2 = Hold(runner, repository, "QA8-bg2", background);
        await WaitForHolderAsync(scheduler, "QA8-bg1");
        await WaitForHolderAsync(scheduler, "QA8-bg2");

        var bg3 = Hold(runner, repository, "QA8-bg3", background);
        await WaitForWaiterAsync(scheduler, "QA8-bg3");
        await AssertStaysAsync(() => IsWaiter(scheduler, "QA8-bg3") && !bg3.IsEntered, "bg3 keeps waiting (repository half)");

        // A Visible run asked for while Background holds 2 of the repository's slots is admitted without waiting.
        var fg1 = Hold(runner, repository, "QA8-fg1", visible);
        await WaitForHolderAsync(scheduler, "QA8-fg1");
        Assert.False(IsWaiter(scheduler, "QA8-fg1"));
        var fg2 = Hold(runner, repository, "QA8-fg2", visible);
        await WaitForHolderAsync(scheduler, "QA8-fg2");

        // The repository is now full; freeing foreground slots leaves bg3 blocked by the Background half alone.
        fg1.Release();
        fg2.Release();
        await WaitUntilAsync(() => scheduler.Snapshot().Holders.Count == 2, "foreground holders to leave");
        await AssertStaysAsync(
            () => IsWaiter(scheduler, "QA8-bg3") && !bg3.IsEntered,
            "bg3 still waits with room in the repository"
        );

        bg1.Release();
        await WaitForHolderAsync(scheduler, "QA8-bg3");
        await RunToCompletionAsync(bg1, bg2, bg3, fg1, fg2);

        // Globally: 4 Background holders on four repositories block a fifth Background run.
        var globalScheduler = new GitProcessScheduler(globalLimit: 8, repositoryLimit: 4);
        var globalRunner = Runner(globalScheduler);
        var backgrounds = Enumerable
            .Range(1, 4)
            .Select(index => Hold(globalRunner, Dir($"g{index}"), $"QA8-g{index}", background))
            .ToList();
        foreach (var run in backgrounds)
            await WaitForHolderAsync(globalScheduler, run.Id);

        var fifth = Hold(globalRunner, Dir("g5"), "QA8-g5", background);
        await WaitForWaiterAsync(globalScheduler, "QA8-g5");
        await AssertStaysAsync(() => IsWaiter(globalScheduler, "QA8-g5"), "the fifth Background run waits at the global half");

        var visibleRun = Hold(globalRunner, Dir("g6"), "QA8-v6", visible);
        await WaitForHolderAsync(globalScheduler, "QA8-v6");
        Assert.False(IsWaiter(globalScheduler, "QA8-v6"));

        backgrounds[0].Release();
        await WaitForHolderAsync(globalScheduler, "QA8-g5");
        await RunToCompletionAsync([.. backgrounds, fifth, visibleRun]);

        // Foreground holders do not count against the half: six Visible holders, then a Background run is admitted.
        var countScheduler = new GitProcessScheduler(globalLimit: 8, repositoryLimit: 4);
        var countRunner = Runner(countScheduler);
        var foreground = Enumerable
            .Range(1, 6)
            .Select(index => Hold(countRunner, Dir($"f{index}"), $"QA8-f{index}", visible))
            .ToList();
        foreach (var run in foreground)
            await WaitForHolderAsync(countScheduler, run.Id);
        var late = Hold(countRunner, Dir("f7"), "QA8-late", background);
        await WaitForHolderAsync(countScheduler, "QA8-late");
        Assert.False(IsWaiter(countScheduler, "QA8-late"));
        await RunToCompletionAsync([.. foreground, late]);
    }

    [Fact(DisplayName = "A9: a waiter blocked by its own repository does not delay a waiter on another repository")]
    public async Task a9_a_full_repository_does_not_block_other_repositories()
    {
        var scheduler = new GitProcessScheduler(globalLimit: 4, repositoryLimit: 1);
        var runner = Runner(scheduler);
        var repositoryA = Dir("a");
        var holder = Hold(runner, repositoryA, "QA9-holder");
        await WaitForHolderAsync(scheduler, "QA9-holder");

        var blocked = Hold(runner, repositoryA, "QA9-blocked", () => new Scopes(GitPriority.Interactive));
        await WaitForWaiterAsync(scheduler, "QA9-blocked");

        var otherB = Hold(runner, Dir("b"), "QA9-b", () => new Scopes(GitPriority.Background));
        var otherC = Hold(runner, Dir("c"), "QA9-c", () => new Scopes(GitPriority.Visible));
        await WaitForHolderAsync(scheduler, "QA9-b");
        await WaitForHolderAsync(scheduler, "QA9-c");
        Assert.True(IsWaiter(scheduler, "QA9-blocked"));
        Assert.False(blocked.IsEntered);

        await RunToCompletionAsync(holder, blocked, otherB, otherC);
    }

    [Fact(
        DisplayName = "A23: a Background waiter whose lane turns Visible is admitted as Visible at the next release, request or Refresh"
    )]
    public async Task a23_a_waiter_that_turns_visible_is_admitted_at_each_trigger()
    {
        foreach (var trigger in new[] { "refresh", "release", "request" })
        {
            var scheduler = new GitProcessScheduler(globalLimit: 8, repositoryLimit: 4);
            var runner = Runner(scheduler);
            var repository = Dir($"repo-{trigger}");
            var other = Dir($"other-{trigger}");
            var current = (int)GitPriority.Background;
            var shown = runner.ForRepository(repository, () => (GitPriority)Volatile.Read(ref current));
            var hidden = runner.ForRepository(repository, () => GitPriority.Background);
            var tag = trigger;

            var bg1 = Hold(hidden, repository, $"QA23-{tag}-bg1");
            var bg2 = Hold(hidden, repository, $"QA23-{tag}-bg2");
            var unrelated = Hold(runner, other, $"QA23-{tag}-unrelated");
            await WaitForHolderAsync(scheduler, $"QA23-{tag}-bg1");
            await WaitForHolderAsync(scheduler, $"QA23-{tag}-bg2");
            await WaitForHolderAsync(scheduler, $"QA23-{tag}-unrelated");

            var turning = Hold(shown, repository, $"QA23-{tag}-turning");
            var stays = Hold(hidden, repository, $"QA23-{tag}-stays");
            await WaitForWaiterAsync(scheduler, $"QA23-{tag}-turning");
            await WaitForWaiterAsync(scheduler, $"QA23-{tag}-stays");
            await AssertStaysAsync(() => !turning.IsEntered && !stays.IsEntered, "both Background waiters wait", 200);

            Volatile.Write(ref current, (int)GitPriority.Visible);
            Held? extra = null;
            switch (trigger)
            {
                case "refresh":
                    scheduler.Refresh();
                    break;
                case "release":
                    unrelated.Release();
                    break;
                default:
                    extra = Hold(runner, Dir($"third-{tag}"), $"QA23-{tag}-extra");
                    break;
            }

            await WaitForHolderAsync(scheduler, $"QA23-{tag}-turning");
            var entry = scheduler.Snapshot().Holders.Single(holder => holder.OperationId == $"QA23-{tag}-turning");
            Assert.Equal(GitPriority.Visible, entry.Priority);
            Assert.True(IsWaiter(scheduler, $"QA23-{tag}-stays"), "the Background waiter stays queued");
            Assert.False(stays.IsEntered);
            Assert.True(IsHolder(scheduler, $"QA23-{tag}-bg1") && IsHolder(scheduler, $"QA23-{tag}-bg2"));

            bg1.Release();
            await WaitForHolderAsync(scheduler, $"QA23-{tag}-stays");
            Held[] all = extra is null ? [bg1, bg2, unrelated, turning, stays] : [bg1, bg2, unrelated, turning, stays, extra];
            await RunToCompletionAsync(all);
        }
    }

    // ---------------------------------------------------------------- A10: priority of a run

    private async Task<GitPriority> PriorityOfAsync(
        GitRunner runner,
        GitProcessScheduler scheduler,
        string directory,
        string id,
        bool read,
        Func<IDisposable>? scope
    )
    {
        var run = Hold(runner, directory, id, scope, read);
        await WaitForHolderAsync(scheduler, id);
        var priority = scheduler.Snapshot().Holders.Single(entry => entry.OperationId == id).Priority;
        await RunToCompletionAsync(run);
        return priority;
    }

    [Fact(DisplayName = "A10: a run's priority follows scope, then the write rule, then the lane, then the runner kind")]
    public async Task a10_priority_resolution()
    {
        var scheduler = new GitProcessScheduler(globalLimit: 8, repositoryLimit: 4);
        var directory = Dir("repo");
        var normal = Runner(scheduler);
        var quiet = Runner(scheduler, nonInteractive: true);
        var laneBackground = normal.ForRepository(directory, () => GitPriority.Background);
        var laneVisible = normal.ForRepository(directory, () => GitPriority.Visible);
        var quietLaneVisible = quiet.ForRepository(directory, () => GitPriority.Visible);
        var counter = 0;
        string Id() => $"QA10-{Interlocked.Increment(ref counter)}";

        // The ambient scope wins over the lane and over the write rule.
        Assert.Equal(
            GitPriority.Interactive,
            await PriorityOfAsync(laneBackground, scheduler, directory, Id(), true, () => new Scopes(GitPriority.Interactive))
        );
        Assert.Equal(
            GitPriority.Background,
            await PriorityOfAsync(normal, scheduler, directory, Id(), false, () => new Scopes(GitPriority.Background))
        );
        Assert.Equal(
            GitPriority.Visible,
            await PriorityOfAsync(quiet, scheduler, directory, Id(), true, () => new Scopes(GitPriority.Visible))
        );
        // Innermost scope wins.
        Assert.Equal(
            GitPriority.Visible,
            await PriorityOfAsync(
                laneBackground,
                scheduler,
                directory,
                Id(),
                true,
                () => new Scopes(GitPriority.Interactive, GitPriority.Visible)
            )
        );

        // A write on a runner without NonInteractive is Interactive, whatever the lane says.
        Assert.Equal(GitPriority.Interactive, await PriorityOfAsync(laneBackground, scheduler, directory, Id(), false, null));
        Assert.Equal(GitPriority.Interactive, await PriorityOfAsync(normal, scheduler, directory, Id(), false, null));

        // Otherwise the lane's function.
        Assert.Equal(GitPriority.Background, await PriorityOfAsync(laneBackground, scheduler, directory, Id(), true, null));
        Assert.Equal(GitPriority.Visible, await PriorityOfAsync(laneVisible, scheduler, directory, Id(), true, null));
        Assert.Equal(GitPriority.Visible, await PriorityOfAsync(quietLaneVisible, scheduler, directory, Id(), false, null));

        // No lane: Visible, or Background on a NonInteractive runner (writes included).
        Assert.Equal(GitPriority.Visible, await PriorityOfAsync(normal, scheduler, directory, Id(), true, null));
        Assert.Equal(GitPriority.Background, await PriorityOfAsync(quiet, scheduler, directory, Id(), true, null));
        Assert.Equal(GitPriority.Background, await PriorityOfAsync(quiet, scheduler, directory, Id(), false, null));

        // Prioritize(null) inside a scope clears it.
        Assert.Equal(
            GitPriority.Background,
            await PriorityOfAsync(
                laneBackground,
                scheduler,
                directory,
                Id(),
                true,
                () => new Scopes(GitPriority.Interactive, null)
            )
        );
        Assert.Equal(
            GitPriority.Interactive,
            await PriorityOfAsync(normal, scheduler, directory, Id(), false, () => new Scopes(GitPriority.Background, null))
        );
        Assert.Equal(
            GitPriority.Visible,
            await PriorityOfAsync(normal, scheduler, directory, Id(), true, () => new Scopes(GitPriority.Interactive, null))
        );
        Assert.Equal(
            GitPriority.Background,
            await PriorityOfAsync(quiet, scheduler, directory, Id(), true, () => new Scopes(GitPriority.Interactive, null))
        );
    }

    // ---------------------------------------------------------------- A11, A13, A28, A30: queue behaviour

    [Fact(DisplayName = "A11: cancelling a queued run throws, leaves the queue, never launches git and tells no observer")]
    public async Task a11_cancelling_a_queued_run()
    {
        var scheduler = new GitProcessScheduler(globalLimit: 1, repositoryLimit: 1);
        var observer = new Observer();
        var runner = Runner(scheduler, observer);
        var directory = Dir("repo");
        var holder = Hold(runner, directory, "QA11-holder");
        await WaitForHolderAsync(scheduler, "QA11-holder");

        using var source = new CancellationTokenSource();
        var queued = runner.RunAsync(
            new GitInvocation(directory, ["-c", "alias.mk=!echo launched > launched.txt", "mk"]) { OperationId = "QA11-queued" },
            source.Token
        );
        await WaitForWaiterAsync(scheduler, "QA11-queued");

        await source.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued.WaitAsync(Patience));
        Assert.False(IsWaiter(scheduler, "QA11-queued"));
        Assert.Empty(scheduler.Snapshot().Waiters);

        await RunToCompletionAsync(holder);
        await Task.Delay(300);
        Assert.False(File.Exists(Path.Combine(directory, "launched.txt")), "git was launched for a cancelled queued run");
        Assert.DoesNotContain("QA11-queued", observer.Started);
        Assert.DoesNotContain("QA11-queued", observer.Completed);
        Assert.Equal(["QA11-holder"], observer.Started.ToArray());

        var next = Hold(runner, directory, "QA11-next");
        await WaitForHolderAsync(scheduler, "QA11-next");
        await RunToCompletionAsync(next);
    }

    [Fact(DisplayName = "A13: a run's Timeout does not expire while it waits for a slot; it counts from launch")]
    public async Task a13_timeout_counts_from_launch()
    {
        var scheduler = new GitProcessScheduler(globalLimit: 1, repositoryLimit: 1);
        var runner = Runner(scheduler);
        var directory = Dir("repo");
        var holder = Hold(runner, directory, "QA13-holder");
        await WaitForHolderAsync(scheduler, "QA13-holder");

        var waiting = Hold(runner, directory, "QA13-waiting", timeout: TimeSpan.FromSeconds(1));
        await WaitForWaiterAsync(scheduler, "QA13-waiting");
        await Task.Delay(TimeSpan.FromSeconds(2.5));
        Assert.False(waiting.Task.IsCompleted, "the run ended while it waited for a slot");
        Assert.True(IsWaiter(scheduler, "QA13-waiting"));

        holder.Release();
        await WaitForHolderAsync(scheduler, "QA13-waiting");
        waiting.Release();
        var result = await waiting.Task.WaitAsync(Patience);
        Assert.True(result.Success, result.StandardError);

        // From launch the timeout does apply: a launched git that never finishes times out.
        var hanging = Hold(runner, directory, "QA13-hanging", timeout: TimeSpan.FromSeconds(1));
        await WaitForHolderAsync(scheduler, "QA13-hanging");
        await Assert.ThrowsAsync<TimeoutException>(() => hanging.Task.WaitAsync(Patience));
    }

    private sealed class ThrowingLauncher : IGitProcessContainment, IGitProcessLauncher
    {
        public int Launches;

        public IGitProcessScope Contain(Process process) => throw new InvalidOperationException("not used");

        public GitLaunchedProcess? Launch(ProcessStartInfo startInfo)
        {
            Interlocked.Increment(ref Launches);
            throw new InvalidOperationException("the host could not launch git");
        }
    }

    [Fact(DisplayName = "A28: a launch that throws and a run cancelled around admission each free their slot")]
    public async Task a28_failed_and_cancelled_runs_free_their_slots()
    {
        var scheduler = new GitProcessScheduler(globalLimit: 2, repositoryLimit: 2);
        var directory = Dir("repo");
        var failing = new ThrowingLauncher();
        var failingRunner = Runner(scheduler, containment: failing);
        var runner = Runner(scheduler);

        for (var attempt = 0; attempt < 6; attempt++)
        {
            await Assert.ThrowsAnyAsync<Exception>(() =>
                failingRunner.RunAsync(new GitInvocation(directory, ["--version"]) { IsRead = false }).WaitAsync(Patience)
            );
        }
        Assert.True(failing.Launches >= 1, "the throwing launcher was never reached");
        Assert.Empty(scheduler.Snapshot().Holders);

        // Cancelled before it asks, and cancelled by the lane function when its slot is being handed out.
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        for (var attempt = 0; attempt < 6; attempt++)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                runner.RunAsync(new GitInvocation(directory, ["--version"]), cancelled.Token).WaitAsync(Patience)
            );
        }
        Assert.Empty(scheduler.Snapshot().Holders);
        Assert.Empty(scheduler.Snapshot().Waiters);

        // Stress the window between admission and launch: release the holder and cancel the waiter together.
        var single = new GitProcessScheduler(globalLimit: 1, repositoryLimit: 1);
        var singleRunner = Runner(single);
        for (var iteration = 0; iteration < 40; iteration++)
        {
            var holder = Hold(singleRunner, directory, $"QA28-h{iteration}");
            await WaitForHolderAsync(single, $"QA28-h{iteration}");
            using var source = new CancellationTokenSource();
            var queued = Hold(singleRunner, directory, $"QA28-q{iteration}", cancellationToken: source.Token);
            queued.Release();
            await WaitForWaiterAsync(single, $"QA28-q{iteration}");
            var cancel = Task.Run(() => source.Cancel());
            var release = Task.Run(holder.Release);
            await Task.WhenAll(cancel, release);
            try
            {
                var result = await queued.Task.WaitAsync(Patience);
                Assert.True(result.Success, result.StandardError);
            }
            catch (OperationCanceledException) { }
            await holder.Task.WaitAsync(Patience);
            await WaitUntilAsync(
                () => single.Snapshot().Holders.Count == 0 && single.Snapshot().Waiters.Count == 0,
                $"iteration {iteration} to leave no holder behind"
            );
        }

        // The scheduler admits as many runs as before.
        var first = Hold(runner, directory, "QA28-after-1");
        var second = Hold(runner, directory, "QA28-after-2");
        await WaitForHolderAsync(scheduler, "QA28-after-1");
        await WaitForHolderAsync(scheduler, "QA28-after-2");
        var third = Hold(runner, directory, "QA28-after-3");
        await WaitForWaiterAsync(scheduler, "QA28-after-3");
        Assert.Equal(2, scheduler.Snapshot().Holders.Count);
        await RunToCompletionAsync(first, second, third);

        var singleFirst = Hold(singleRunner, directory, "QA28-single-1");
        await WaitForHolderAsync(single, "QA28-single-1");
        var singleSecond = Hold(singleRunner, directory, "QA28-single-2");
        await WaitForWaiterAsync(single, "QA28-single-2");
        await RunToCompletionAsync(singleFirst, singleSecond);
    }

    [Fact(DisplayName = "A28: a queued run cancelled after its admission frees its slot for the next queued run")]
    public async Task a28_a_queued_run_cancelled_after_admission_frees_its_slot()
    {
        var scheduler = new GitProcessScheduler(globalLimit: 1, repositoryLimit: 1);
        var source = NewSource();
        var runner = Runner(scheduler, new CancelOnStart("QA28-cancelled", source));
        var directory = Dir("repo");
        var holder = Hold(runner, directory, "QA28-holder");
        await WaitForHolderAsync(scheduler, "QA28-holder");
        var cancelled = Hold(runner, directory, "QA28-cancelled", cancellationToken: source.Token);
        await WaitForWaiterAsync(scheduler, "QA28-cancelled");
        var next = Hold(runner, directory, "QA28-next");
        await WaitForWaiterAsync(scheduler, "QA28-next");

        holder.Release();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.Task.WaitAsync(Patience));
        Assert.False(cancelled.IsEntered, "git was launched for a run cancelled before its launch");
        await WaitForHolderAsync(scheduler, "QA28-next");
        Assert.False(IsHolder(scheduler, "QA28-cancelled"));
        await RunToCompletionAsync(holder, next);
    }

    // Cancels one run from OnStarted, which the runner calls after the run's admission and before git launches.
    private sealed class CancelOnStart(string id, CancellationTokenSource source) : IGitRunObserver
    {
        public void OnStarted(GitRunStarted run)
        {
            if (run.OperationId == id)
                source.Cancel();
        }

        public void OnCompleted(GitRunCompleted run) { }
    }

    [Fact(
        DisplayName = "A30: a lane function that throws first fails the run before it queues; a later throw keeps its last value"
    )]
    public async Task a30_lane_function_failures()
    {
        var scheduler = new GitProcessScheduler(globalLimit: 1, repositoryLimit: 1);
        var runner = Runner(scheduler);
        var directory = Dir("repo");
        var holder = Hold(runner, directory, "QA30-holder");
        await WaitForHolderAsync(scheduler, "QA30-holder");

        var broken = runner.ForRepository(directory, () => throw new InvalidOperationException("lane failure"));
        await Assert.ThrowsAnyAsync<Exception>(() =>
            broken.RunAsync(new GitInvocation(directory, ["--version"]) { OperationId = "QA30-broken" }).WaitAsync(Patience)
        );
        Assert.False(IsWaiter(scheduler, "QA30-broken"));
        Assert.Empty(scheduler.Snapshot().Waiters);
        Assert.Single(scheduler.Snapshot().Holders);

        var calls = 0;
        var flaky = runner.ForRepository(
            directory,
            () => Interlocked.Increment(ref calls) == 1 ? GitPriority.Background : throw new InvalidOperationException("later")
        );
        var queued = Hold(flaky, directory, "QA30-queued");
        await WaitForWaiterAsync(scheduler, "QA30-queued");
        holder.Release();
        await WaitForHolderAsync(scheduler, "QA30-queued");
        Assert.Equal(
            GitPriority.Background,
            scheduler.Snapshot().Holders.Single(entry => entry.OperationId == "QA30-queued").Priority
        );
        await RunToCompletionAsync(holder, queued);
    }

    // ---------------------------------------------------------------- A12: no deadlocks

    private static byte[] FastImportStream(int commits)
    {
        var text = new StringBuilder();
        for (var index = 1; index <= commits; index++)
        {
            text.Append("commit refs/heads/main\nmark :").Append(index).Append('\n');
            text.Append("committer QA <qa@example.invalid> ").Append(1_700_000_000 + index).Append(" +0000\n");
            var message = $"commit {index} with a message long enough to fill the pipe quickly";
            text.Append("data ").Append(message.Length).Append('\n').Append(message).Append('\n');
            if (index > 1)
                text.Append("from :").Append(index - 1).Append('\n');
            var content = $"{index}\n";
            text.Append("M 644 inline f.txt\ndata ").Append(content.Length).Append('\n').Append(content).Append('\n');
        }
        return Encoding.UTF8.GetBytes(text.ToString());
    }

    [Fact(
        DisplayName = "A12: eight concurrent GitLog.ReadAsync loops that run git inside finish; an in-flow run is admitted at once with one warning"
    )]
    public async Task a12_no_deadlock_for_log_loops_and_in_flow_runs()
    {
        var scheduler = new GitProcessScheduler(globalLimit: 8, repositoryLimit: 4);
        var runner = Runner(scheduler);
        var repository = await InitRepositoryAsync("repo");
        var import = await runner.RunAsync(
            new GitInvocation(repository, ["fast-import", "--quiet"]) { IsRead = false, StandardInput = FastImportStream(3000) }
        );
        Assert.True(import.Success, import.StandardError);
        await GitAsync(runner, repository, "symbolic-ref", "HEAD", "refs/heads/main");
        var opened = await RepositoryLocator.OpenAsync(runner, repository);
        Assert.True(opened.Success, opened.Message);

        async Task<int> LoopAsync()
        {
            var commits = 0;
            await foreach (var commit in GitLog.ReadAsync(runner, opened.Layout, new LogQuery(["refs/heads/main"])))
            {
                commits++;
                if (commits % 500 == 0)
                {
                    var inner = await runner.RunAsync(new GitInvocation(repository, ["rev-parse", commit.Sha]));
                    Assert.True(inner.Success, inner.StandardError);
                }
            }
            return commits;
        }

        var loops = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(LoopAsync)))
            .WaitAsync(TimeSpan.FromSeconds(120));
        Assert.All(loops, count => Assert.Equal(3000, count));
        await WaitUntilAsync(() => scheduler.Snapshot().Holders.Count == 0, "all slots to be free after the loops");

        // A run asked for from a RunStreamingAsync consumer while every slot is held. The outer git must still be
        // running when the consumer starts the nested run: its slot is freed the moment git exits, and a run started
        // after that is outside the flow by contract. cat-file --batch answers the first line and then waits for
        // more input, which the gate holds back until the nested run has returned.
        var tight = new GitProcessScheduler(globalLimit: 1, repositoryLimit: 1);
        var tightRunner = Runner(tight);
        var listener = new WarningListener();
        Trace.Listeners.Add(listener);
        using var input = new LineThenGate("HEAD\n");
        try
        {
            var nestedDone = false;
            var outer = await tightRunner
                .RunStreamingAsync(
                    new GitInvocation(repository, ["cat-file", "--batch"])
                    {
                        OperationId = "QA12-outer",
                        StandardInputStream = input,
                    },
                    _ =>
                    {
                        if (nestedDone)
                            return true;
                        nestedDone = true;
                        try
                        {
                            var nested = tightRunner
                                .RunAsync(new GitInvocation(repository, ["rev-parse", "HEAD"]) { OperationId = "QA12-nested" })
                                .GetAwaiter()
                                .GetResult();
                            Assert.True(nested.Success, nested.StandardError);
                        }
                        finally
                        {
                            input.Release();
                        }
                        return true;
                    }
                )
                .WaitAsync(TimeSpan.FromSeconds(60));
            Assert.True(outer.Success, outer.StandardError);
            Assert.True(nestedDone);
        }
        finally
        {
            // A timed-out outer run would otherwise leave cat-file waiting on its input for the rest of the process.
            input.Release();
            Trace.Listeners.Remove(listener);
        }

        var warnings = listener.Warnings.Where(text => text.Contains("QA12-nested", StringComparison.Ordinal)).ToArray();
        Assert.Single(warnings);
        await WaitUntilAsync(() => tight.Snapshot().Holders.Count == 0, "the in-flow run to free its slot");
    }

    // ---------------------------------------------------------------- A14, A15, A16, A27: output

    [Fact(DisplayName = "A14: RunAsync on a 32 MiB blob allocates at most 1.1x the output with a hint and 2.1x without")]
    public async Task a14_run_async_allocation_bounds()
    {
        var runner = Runner(new GitProcessScheduler());
        var repository = await InitRepositoryAsync("repo");
        var content = new byte[32 * 1024 * 1024];
        new Random(14).NextBytes(content);
        var sha = await WriteBlobAsync(repository, content);

        // Warm up so one-time costs (JIT, pools of other sizes) stay out of the measured window.
        var warm = await runner.RunAsync(new GitInvocation(repository, ["cat-file", "-s", sha]));
        Assert.Equal(content.Length.ToString(System.Globalization.CultureInfo.InvariantCulture), warm.OutputText.Trim());

        async Task<(long Allocated, GitRunResult Result)> MeasureAsync(long? hint)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            var before = GC.GetTotalAllocatedBytes(precise: true);
            var result = await runner.RunAsync(
                new GitInvocation(repository, ["cat-file", "blob", sha]) { ExpectedOutputBytes = hint }
            );
            var after = GC.GetTotalAllocatedBytes(precise: true);
            return (after - before, result);
        }

        var (unhinted, unhintedResult) = await MeasureAsync(null);
        Assert.True(unhintedResult.Success, unhintedResult.StandardError);
        Assert.True(content.AsSpan().SequenceEqual(unhintedResult.StandardOutput), "unhinted output differs from the blob");
        Assert.True(
            unhinted <= content.Length * 2.1,
            $"unhinted run allocated {unhinted / (double)content.Length:F2}x the output"
        );

        unhintedResult = null!;
        var (hinted, hintedResult) = await MeasureAsync(content.Length);
        Assert.True(hintedResult.Success, hintedResult.StandardError);
        Assert.True(content.AsSpan().SequenceEqual(hintedResult.StandardOutput), "hinted output differs from the blob");
        Assert.True(hinted <= content.Length * 1.1, $"hinted run allocated {hinted / (double)content.Length:F2}x the output");
    }

    [Fact(DisplayName = "A15: OutputText returns the same string on every read and a with copy decodes its own bytes")]
    public void a15_output_text_is_cached_per_array()
    {
        var original = new GitRunResult(["x"], 0, Encoding.UTF8.GetBytes("first café"), "", TimeSpan.Zero);

        var one = original.OutputText;
        var two = original.OutputText;
        Assert.Equal("first café", one);
        Assert.Same(one, two);

        var copy = original with { StandardOutput = Encoding.UTF8.GetBytes("second") };
        Assert.Equal("second", copy.OutputText);
        Assert.Same(copy.OutputText, copy.OutputText);
        Assert.Same(one, original.OutputText);
        Assert.Equal("first café", original.OutputText);

        var fresh = new GitRunResult(["x"], 0, Encoding.UTF8.GetBytes("before"), "", TimeSpan.Zero);
        var copiedBeforeRead = fresh with { StandardOutput = Encoding.UTF8.GetBytes("after") };
        Assert.Equal("before", fresh.OutputText);
        Assert.Equal("after", copiedBeforeRead.OutputText);
    }

    [Fact(DisplayName = "A16: MaxOutputBytes stops git and returns exactly the first bytes, truncated and successful")]
    public async Task a16_output_cap()
    {
        var runner = Runner(new GitProcessScheduler());
        var repository = await InitRepositoryAsync("repo");
        var content = Patterned(200_000);
        var sha = await WriteBlobAsync(repository, content);

        var capped = await runner.RunAsync(new GitInvocation(repository, ["cat-file", "blob", sha]) { MaxOutputBytes = 1000 });
        Assert.True(capped.IsTruncated);
        Assert.True(capped.Success);
        Assert.Equal(content.AsSpan(0, 1000).ToArray(), capped.StandardOutput);

        var atCap = await runner.RunAsync(
            new GitInvocation(repository, ["cat-file", "blob", sha]) { MaxOutputBytes = content.Length }
        );
        Assert.False(atCap.IsTruncated);
        Assert.True(atCap.Success);
        Assert.Equal(content, atCap.StandardOutput);

        var underCap = await runner.RunAsync(
            new GitInvocation(repository, ["cat-file", "blob", sha]) { MaxOutputBytes = content.Length + 5000 }
        );
        Assert.False(underCap.IsTruncated);
        Assert.Equal(content, underCap.StandardOutput);

        var oneOver = await runner.RunAsync(
            new GitInvocation(repository, ["cat-file", "blob", sha]) { MaxOutputBytes = content.Length - 1 }
        );
        Assert.True(oneOver.IsTruncated);
        Assert.True(oneOver.Success);
        Assert.Equal(content.AsSpan(0, content.Length - 1).ToArray(), oneOver.StandardOutput);

        // Output that never ends: the cap stops git.
        var endless = await runner
            .RunAsync(new GitInvocation(repository, ["-c", "alias.endless=!yes", "endless"]) { MaxOutputBytes = 1001 })
            .WaitAsync(TimeSpan.FromSeconds(60));
        Assert.True(endless.IsTruncated);
        Assert.True(endless.Success);
        Assert.Equal(1001, endless.StandardOutput.Length);
        Assert.Equal(string.Concat(Enumerable.Repeat("y\n", 501))[..1001], endless.OutputText);
    }

    [Fact(
        DisplayName = "A27: ExpectedOutputBytes too small, too large or zero still returns exactly git's output; negative throws"
    )]
    public async Task a27_output_hint_never_changes_the_output()
    {
        var observer = new Observer();
        var runner = Runner(new GitProcessScheduler(), observer);
        var repository = await InitRepositoryAsync("repo");
        var content = Patterned(200_000);
        var sha = await WriteBlobAsync(repository, content);

        foreach (long hint in new long[] { 1, 10, 100_000, 199_999, 200_000, 200_001, 50_000_000, 0 })
        {
            var result = await runner.RunAsync(
                new GitInvocation(repository, ["cat-file", "blob", sha]) { ExpectedOutputBytes = hint }
            );
            Assert.True(result.Success, result.StandardError);
            Assert.Equal(content, result.StandardOutput);
        }

        var empty = await runner.RunAsync(new GitInvocation(repository, ["cat-file", "-e", sha]) { ExpectedOutputBytes = 5000 });
        Assert.Empty(empty.StandardOutput);

        var startedBefore = observer.Started.Count;
        foreach (long hint in new long[] { -1, long.MinValue })
        {
            await Assert.ThrowsAnyAsync<Exception>(async () =>
                await runner.RunAsync(
                    new GitInvocation(repository, ["-c", "alias.mk=!echo launched > launched.txt", "mk"])
                    {
                        ExpectedOutputBytes = hint,
                    }
                )
            );
        }
        await Task.Delay(300);
        Assert.Equal(startedBefore, observer.Started.Count);
        Assert.False(File.Exists(Path.Combine(repository, "launched.txt")), "git started for a negative hint");
    }

    // ---------------------------------------------------------------- A17: UTF-8 checks in staging

    private static byte[] Bytes(params object[] parts)
    {
        var bytes = new List<byte>();
        foreach (var part in parts)
        {
            switch (part)
            {
                case string text:
                    bytes.AddRange(Encoding.UTF8.GetBytes(text));
                    break;
                case byte single:
                    bytes.Add(single);
                    break;
                case (byte value, int count):
                    bytes.AddRange(Enumerable.Repeat(value, count));
                    break;
                default:
                    throw new ArgumentException("unsupported part");
            }
        }
        return [.. bytes];
    }

    [Fact(
        DisplayName = "A17: staging refuses non-UTF-8 content whose first invalid byte lies past 80 KiB and accepts a straddling character"
    )]
    public async Task a17_staging_utf8_checks()
    {
        var runner = Runner(new GitProcessScheduler());

        async Task<(RepositoryLayout Layout, string Path, string Directory)> PrepareAsync(
            string name,
            byte[] indexed,
            byte[] working
        )
        {
            var directory = await InitRepositoryAsync(name);
            var file = Path.Combine(directory, "f.txt");
            await File.WriteAllBytesAsync(file, indexed);
            await GitAsync(runner, directory, "add", "--", "f.txt");
            await File.WriteAllBytesAsync(file, working);
            var opened = await RepositoryLocator.OpenAsync(runner, directory);
            Assert.True(opened.Success, opened.Message);
            return (opened.Layout, "f.txt", directory);
        }

        async Task<byte[]> PatchAsync(string directory)
        {
            var diff = await runner.RunAsync(new GitInvocation(directory, ["diff", "--no-color", "--", "f.txt"]));
            Assert.True(diff.Success, diff.StandardError);
            Assert.NotEmpty(diff.StandardOutput);
            return diff.StandardOutput;
        }

        async Task<string> IndexedAsync(string directory) =>
            (await GitAsync(runner, directory, "ls-files", "-s")).OutputText.Trim();

        // The index blob is not UTF-8: its first invalid byte is at offset 100000, past the first 80 KiB chunk.
        var badBlob = await PrepareAsync(
            "bad-blob",
            Bytes(((byte)'a', 100_000), (byte)0xFF, "\ntail\n"),
            Bytes(((byte)'a', 100_000), "b\ntail cafe\n")
        );
        var before = await IndexedAsync(badBlob.Directory);
        var refusedBlob = await GitStaging.ApplyPatchAsync(
            runner,
            badBlob.Layout,
            await PatchAsync(badBlob.Directory),
            ApplyMode.Stage
        );
        Assert.False(refusedBlob.Success);
        Assert.Contains("not UTF-8", refusedBlob.Run.StandardError, StringComparison.Ordinal);
        Assert.Equal(before, await IndexedAsync(badBlob.Directory));

        // The work-tree file is not UTF-8, the index blob is.
        var badFile = await PrepareAsync(
            "bad-file",
            Bytes(((byte)'a', 100_000), "b\ntail\n"),
            Bytes(((byte)'a', 100_000), (byte)0xFF, "\ntail cafe\n")
        );
        before = await IndexedAsync(badFile.Directory);
        var refusedFile = await GitStaging.ApplyPatchAsync(
            runner,
            badFile.Layout,
            await PatchAsync(badFile.Directory),
            ApplyMode.Stage
        );
        Assert.False(refusedFile.Success);
        Assert.Contains("not UTF-8", refusedFile.Run.StandardError, StringComparison.Ordinal);
        Assert.Equal(before, await IndexedAsync(badFile.Directory));

        // Valid UTF-8 with a two-byte character at every odd offset, so every even chunk boundary splits one.
        var straddle = Bytes("a", string.Concat(Enumerable.Repeat("é", 70_000)), "\ntail\n");
        var straddleNew = Bytes("a", string.Concat(Enumerable.Repeat("é", 70_000)), "\ntail café\n");
        var good = await PrepareAsync("good", straddle, straddleNew);
        before = await IndexedAsync(good.Directory);
        var accepted = await GitStaging.ApplyPatchAsync(runner, good.Layout, await PatchAsync(good.Directory), ApplyMode.Stage);
        Assert.True(accepted.Success, accepted.Run.StandardError);
        Assert.NotEqual(before, await IndexedAsync(good.Directory));
        var staged = await runner.RunAsync(new GitInvocation(good.Directory, ["cat-file", "blob", ":0:f.txt"]));
        Assert.Equal(straddleNew, staged.StandardOutput);
    }

    // ---------------------------------------------------------------- A19: tree kill off the cancelling thread

    private sealed class RecordingContainment : IGitProcessContainment
    {
        public Process? Process;
        public int Terminates;
        public int TreeKillsAtTerminate = -1;
        public Func<int>? TreeKills;

        public IGitProcessScope Contain(Process process)
        {
            Process = process;
            return new RecordingScope(this);
        }

        private sealed class RecordingScope(RecordingContainment owner) : IGitProcessScope
        {
            public void Terminate()
            {
                owner.TreeKillsAtTerminate = owner.TreeKills?.Invoke() ?? -2;
                Interlocked.Increment(ref owner.Terminates);
            }

            public void Dispose() { }
        }
    }

    [Fact(
        DisplayName = "A19: cancelling a run the runner started ends its tree; the tree kill is pooled and runs before Terminate"
    )]
    public async Task a19_tree_kill_runs_on_the_pool_before_the_scope()
    {
        var containment = new RecordingContainment();
        var runner = Runner(scheduler: null, containment: containment);
        var directory = Dir("repo");
        using var source = new CancellationTokenSource();

        var process = runner.Start(
            new GitInvocation(directory, ["-c", "alias.slow=!echo ready; while :; do sleep 1; done", "slow"]),
            source.Token
        );
        try
        {
            containment.TreeKills = () => process.TreeKillsForTest;
            using var reader = new StreamReader(process.StandardOutput, Encoding.UTF8);
            Assert.Equal("ready", await reader.ReadLineAsync().WaitAsync(Patience));

            var cancellerThread = 0;
            var thread = new Thread(() =>
            {
                cancellerThread = Environment.CurrentManagedThreadId;
                source.Cancel();
            });
            thread.Start();
            thread.Join();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => process.Completion.WaitAsync(Patience));
            Assert.True(containment.Process!.WaitForExit(15_000), "git is still running");
            Assert.Equal("", await reader.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(15)));
            await process.DisposeAsync();

            Assert.Equal(1, process.TreeKillsForTest);
            Assert.True(process.TreeKillOnThreadPoolForTest, "the tree kill did not run on a thread-pool thread");
            Assert.NotEqual(cancellerThread, process.TreeKillThreadIdForTest);
            Assert.Equal(1, containment.Terminates);
            Assert.Equal(1, containment.TreeKillsAtTerminate);
        }
        finally
        {
            await process.DisposeAsync();
        }
    }

    // ---------------------------------------------------------------- A25: snapshot and long waits

    [Fact(
        DisplayName = "A25: Snapshot lists holders and waiters; a long wait raises LongWait once with one trace warning naming ids only"
    )]
    public async Task a25_snapshot_and_long_wait()
    {
        var clock = new ManualClock();
        var scheduler = new GitProcessScheduler(1, 1, TimeSpan.FromSeconds(10), clock);
        var runner = Runner(scheduler);
        var directory = Dir("repo");
        var raised = new ConcurrentQueue<GitSchedulerWait>();
        scheduler.LongWait += wait => raised.Enqueue(wait);
        var listener = new WarningListener();
        Trace.Listeners.Add(listener);
        try
        {
            var holder = Hold(runner, directory, "QA25-holder");
            await WaitForHolderAsync(scheduler, "QA25-holder");

            var secret = "https://user:s3cret-token@example.invalid/x.git";
            var source = NewSource();
            var waiter = runner.RunAsync(
                new GitInvocation(directory, ["ls-remote", secret]) { OperationId = "QA25-waiter" },
                source.Token
            );
            await WaitForWaiterAsync(scheduler, "QA25-waiter");

            var snapshot = scheduler.Snapshot();
            var expectedRepository = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
            var holderEntry = Assert.Single(snapshot.Holders);
            var waiterEntry = Assert.Single(snapshot.Waiters);
            Assert.Equal("QA25-holder", holderEntry.OperationId);
            Assert.Equal("QA25-waiter", waiterEntry.OperationId);
            Assert.Equal(GitPriority.Visible, holderEntry.Priority);
            Assert.Equal(GitPriority.Visible, waiterEntry.Priority);
            Assert.Equal(expectedRepository, holderEntry.Repository, ignoreCase: true);
            Assert.Equal(expectedRepository, waiterEntry.Repository, ignoreCase: true);

            await clock.AdvanceWhenArmedAsync(TimeSpan.FromSeconds(9));
            Assert.Empty(raised);

            await clock.AdvanceWhenArmedAsync(TimeSpan.FromSeconds(2));
            await WaitUntilAsync(() => !raised.IsEmpty, "LongWait to be raised");
            clock.Advance(TimeSpan.FromMinutes(5));
            await Task.Delay(200);

            var wait = Assert.Single(raised);
            Assert.Equal("QA25-waiter", wait.Waiter.OperationId);
            var heldRun = Assert.Single(wait.Holders);
            Assert.Equal("QA25-holder", heldRun.OperationId);

            var warnings = listener.Warnings.Where(text => text.Contains("QA25-waiter", StringComparison.Ordinal)).ToArray();
            var warning = Assert.Single(warnings);
            Assert.Contains("QA25-holder", warning, StringComparison.Ordinal);
            Assert.Contains("ls-remote", warning, StringComparison.Ordinal);
            Assert.Contains("hash-object", warning, StringComparison.Ordinal);
            Assert.Contains(expectedRepository, warning, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("s3cret", warning, StringComparison.Ordinal);
            Assert.DoesNotContain("example.invalid", warning, StringComparison.Ordinal);
            Assert.DoesNotContain("s3cret", string.Join('\n', listener.Warnings), StringComparison.Ordinal);

            await source.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiter.WaitAsync(Patience));
            await RunToCompletionAsync(holder);
        }
        finally
        {
            Trace.Listeners.Remove(listener);
        }
    }

    // ---------------------------------------------------------------- A29: keys

    [Fact(
        DisplayName = "A29: worktrees of one repository share its limit through their lanes; spellings of one directory share a key"
    )]
    public async Task a29_shared_repository_keys()
    {
        var plain = Runner(scheduler: null);
        var main = await InitRepositoryAsync("main");
        await File.WriteAllTextAsync(Path.Combine(main, "f.txt"), "x");
        await GitAsync(plain, main, "add", "--", "f.txt");
        await GitAsync(plain, main, "commit", "-q", "-m", "one");
        var worktree = Path.Combine(_root, "linked");
        await GitAsync(plain, main, "worktree", "add", "-q", worktree);

        var openedMain = await RepositoryLocator.OpenAsync(plain, main);
        var openedLinked = await RepositoryLocator.OpenAsync(plain, worktree);
        Assert.True(openedMain.Success && openedLinked.Success);
        Assert.Equal(openedMain.Layout.CommonDir, openedLinked.Layout.CommonDir, ignoreCase: true);
        Assert.NotEqual(openedMain.Layout.CommandDirectory, openedLinked.Layout.CommandDirectory);

        var scheduler = new GitProcessScheduler(globalLimit: 8, repositoryLimit: 2);
        var shared = Runner(scheduler);
        var laneMain = shared.ForRepository(openedMain.Layout.CommonDir, () => GitPriority.Visible);
        var laneLinked = shared.ForRepository(openedLinked.Layout.CommonDir, () => GitPriority.Visible);

        var first = Hold(laneMain, openedMain.Layout.CommandDirectory, "QA29-main");
        var second = Hold(laneLinked, openedLinked.Layout.CommandDirectory, "QA29-linked-1");
        await WaitForHolderAsync(scheduler, "QA29-main");
        await WaitForHolderAsync(scheduler, "QA29-linked-1");
        var third = Hold(laneLinked, openedLinked.Layout.CommandDirectory, "QA29-linked-2");
        await WaitForWaiterAsync(scheduler, "QA29-linked-2");
        await AssertStaysAsync(() => !third.IsEntered, "the third run waits on the shared limit", 200);
        await RunToCompletionAsync(first, second, third);

        if (!OperatingSystem.IsWindows())
            return;

        var directory = Dir("Spelling");
        var spelled = new GitProcessScheduler(globalLimit: 8, repositoryLimit: 1);
        var runner = Runner(spelled);
        var original = Hold(runner, directory, "QA29-spell-1");
        await WaitForHolderAsync(spelled, "QA29-spell-1");

        var upper = Hold(runner, directory.ToUpperInvariant(), "QA29-spell-2");
        await WaitForWaiterAsync(spelled, "QA29-spell-2");
        var trailing = Hold(runner, directory + Path.DirectorySeparatorChar, "QA29-spell-3");
        await WaitForWaiterAsync(spelled, "QA29-spell-3");
        await AssertStaysAsync(() => !upper.IsEntered && !trailing.IsEntered, "other spellings wait on the same key", 200);
        var snapshot = spelled.Snapshot();
        Assert.Single(snapshot.Holders);
        Assert.Equal(2, snapshot.Waiters.Count);
        Assert.All(snapshot.Waiters, entry => Assert.Equal(snapshot.Holders[0].Repository, entry.Repository, ignoreCase: true));
        await RunToCompletionAsync(original, upper, trailing);
    }
}
