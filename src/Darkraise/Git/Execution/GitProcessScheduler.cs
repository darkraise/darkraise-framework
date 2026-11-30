using System.Diagnostics;
using System.Runtime.ExceptionServices;

namespace Darkraise.Git.Execution;

public enum GitPriority
{
    Interactive,
    Visible,
    Background,
}

// Background runs hold at most half of either limit, so a burst of background work always leaves room for runs the
// user waits on.
public sealed class GitProcessScheduler
{
    public const int DefaultGlobalLimit = 8;
    public const int DefaultRepositoryLimit = 4;

    // Static initializers run in text order: everything an instance constructor reads is declared before Shared.
    public static readonly TimeSpan DefaultLongWait = TimeSpan.FromSeconds(10);

    // The longest due time TimeProvider.System's timer accepts.
    private static readonly TimeSpan MaxLongWait = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    private static readonly StringComparer KeyComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    private static readonly string[] ValuedGlobalOptions =
    [
        "-c",
        "-C",
        "--git-dir",
        "--work-tree",
        "--namespace",
        "--super-prefix",
        "--config-env",
        "--exec-path",
    ];

    private static readonly string[] FlagGlobalOptions =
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

    private static readonly AsyncLocal<GitPriority?> Ambient = new();
    private static readonly AsyncLocal<GitSlot?> FlowSlot = new();

    private static readonly GitProcessScheduler SharedInstance = new();

    private readonly Lock _gate = new();
    private readonly Dictionary<string, RepositoryHolders> _repositories = new(KeyComparer);
    private readonly List<Waiter> _waiters = [];
    private readonly List<GitSlot> _holders = [];
    private readonly TimeSpan _longWait;
    private readonly TimeProvider _time;
    private int _backgroundHolders;
    private long _arrivals;

    public GitProcessScheduler(int globalLimit = DefaultGlobalLimit, int repositoryLimit = DefaultRepositoryLimit)
        : this(globalLimit, repositoryLimit, DefaultLongWait, TimeProvider.System) { }

    public GitProcessScheduler(int globalLimit, int repositoryLimit, TimeSpan longWait, TimeProvider time)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(globalLimit, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(repositoryLimit, 1);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(longWait, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(longWait, MaxLongWait);
        ArgumentNullException.ThrowIfNull(time);
        GlobalLimit = globalLimit;
        RepositoryLimit = repositoryLimit;
        _longWait = longWait;
        _time = time;
    }

    public static GitProcessScheduler Shared => SharedInstance;

    // Raised once per run that has waited the long-wait time for a slot. It carries command labels, never arguments.
    public event Action<GitSchedulerWait>? LongWait;

    internal int GlobalLimit { get; }

    internal int RepositoryLimit { get; }

    private int BackgroundGlobalLimit => Math.Max(1, GlobalLimit / 2);

    private int BackgroundRepositoryLimit => Math.Max(1, RepositoryLimit / 2);

    // Runs started in the calling flow take this priority; null clears an outer scope's.
    public static IDisposable Prioritize(GitPriority? priority)
    {
        var previous = Ambient.Value;
        Ambient.Value = priority;
        return new AmbientScope(previous);
    }

    internal static (GitPriority? Priority, Func<GitPriority>? Lane) Resolve(
        bool isRead,
        bool nonInteractive,
        Func<GitPriority>? lane
    )
    {
        if (Ambient.Value is { } scoped)
            return (scoped, null);
        if (!isRead && !nonInteractive)
            return (GitPriority.Interactive, null);
        if (lane is not null)
            return (null, lane);
        return (nonInteractive ? GitPriority.Background : GitPriority.Visible, null);
    }

    internal static void MarkFlow(GitSlot slot) => FlowSlot.Value = slot;

    public void Refresh() => HandOut();

    public GitSchedulerSnapshot Snapshot()
    {
        lock (_gate)
        {
            var holders = _holders
                .Select(slot => new GitSchedulerEntry(slot.OperationId, slot.Arguments, slot.Key, slot.Priority, slot.Since))
                .ToList();
            var waiters = _waiters
                .OrderBy(waiter => waiter.Priority)
                .ThenBy(waiter => waiter.Arrival)
                .Select(waiter => new GitSchedulerEntry(
                    waiter.Request.OperationId,
                    waiter.Request.Arguments,
                    waiter.Key,
                    waiter.Priority,
                    waiter.Since
                ))
                .ToList();
            return new GitSchedulerSnapshot(holders, waiters);
        }
    }

    internal static string NormalizeKey(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    internal static string CommandLabel(IReadOnlyList<string> arguments)
    {
        for (var index = 0; index < arguments.Count; index++)
        {
            var argument = arguments[index];
            if (ValuedGlobalOptions.Contains(argument))
            {
                index++;
                continue;
            }
            if (argument.StartsWith('-'))
            {
                if (
                    FlagGlobalOptions.Contains(argument)
                    || ValuedGlobalOptions.Any(option => argument.StartsWith(option + "=", StringComparison.Ordinal))
                )
                    continue;
                return "?";
            }
            return IsCommandName(argument) ? argument : "?";
        }
        return "?";
    }

    private static bool IsCommandName(string argument)
    {
        if (argument.Length == 0 || argument[0] is < 'a' or > 'z')
            return false;
        foreach (var character in argument)
        {
            if (character is not ((>= 'a' and <= 'z') or (>= '0' and <= '9') or '-'))
                return false;
        }
        return true;
    }

    internal Task<GitSlot> AcquireAsync(GitSlotRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (cancellationToken.IsCancellationRequested)
            return Task.FromCanceled<GitSlot>(cancellationToken);

        var key = NormalizeKey(request.Repository);
        var priority = request.Priority ?? request.Lane!();
        if (FlowSlot.Value is { IsReleased: false } held && held.Scheduler == this)
            return Task.FromResult(AdmitInFlow(request, key, priority));

        var waiter = new Waiter(this, request, key, priority, cancellationToken);
        // Registered before the waiter is queued, so a hand-out never sees a waiter whose registration is unset.
        waiter.Registration = cancellationToken.Register(static state => ((Waiter)state!).Owner.Cancel((Waiter)state!), waiter);
        lock (_gate)
        {
            if (waiter.State == WaiterState.Queued)
            {
                waiter.Arrival = _arrivals++;
                waiter.Since = _time.GetUtcNow();
                _waiters.Add(waiter);
            }
        }
        HandOut();
        Exception? timerFailure = null;
        lock (_gate)
        {
            // Created only for a waiter still queued; admission and cancellation dispose it under the same lock order.
            if (waiter.State == WaiterState.Queued)
            {
                try
                {
                    waiter.Timer = CreateLongWaitTimer(waiter);
                }
                catch (Exception exception)
                {
                    // A waiter left queued would be admitted to a task nobody awaits, and its slot never freed.
                    waiter.State = WaiterState.Cancelled;
                    _waiters.Remove(waiter);
                    timerFailure = exception;
                }
            }
        }
        if (timerFailure is not null)
        {
            waiter.Registration.Dispose();
            HandOut();
            ExceptionDispatchInfo.Throw(timerFailure);
        }
        return waiter.Completion.Task;
    }

    // TimeProvider.System's timer captures the execution context, which would run LongWait handlers, and any git they
    // start, under the queued caller's Prioritize scope.
    private ITimer CreateLongWaitTimer(Waiter waiter)
    {
        if (ExecutionContext.IsFlowSuppressed())
            return Create();
        using (ExecutionContext.SuppressFlow())
            return Create();

        ITimer Create() =>
            _time.CreateTimer(
                static state => ((Waiter)state!).Owner.OnLongWait((Waiter)state!),
                waiter,
                _longWait,
                Timeout.InfiniteTimeSpan
            );
    }

    // A run started inside an admitted run is part of it: queuing it behind its own holder could deadlock the flow.
    private GitSlot AdmitInFlow(GitSlotRequest request, string key, GitPriority priority)
    {
        GitSlot slot;
        lock (_gate)
        {
            slot = new GitSlot(this, request, key, priority, _time.GetUtcNow(), admittedInFlow: true);
            Count(slot, 1);
        }
        TraceWarning(
            $"git scheduler: {Describe(request.OperationId, CommandLabel(request.Arguments), key)} asked for a slot inside an admitted run and was admitted at once"
        );
        return slot;
    }

    private void Cancel(Waiter waiter)
    {
        lock (_gate)
        {
            if (waiter.State != WaiterState.Queued)
                return;
            waiter.State = WaiterState.Cancelled;
            _waiters.Remove(waiter);
        }
        waiter.Timer?.Dispose();
        waiter.Completion.TrySetCanceled(waiter.Token);
    }

    private void OnLongWait(Waiter waiter)
    {
        GitSchedulerWait wait;
        lock (_gate)
        {
            if (waiter.State != WaiterState.Queued || waiter.Reported)
                return;
            waiter.Reported = true;
            wait = new GitSchedulerWait(
                new GitSchedulerRun(
                    waiter.Request.OperationId,
                    CommandLabel(waiter.Request.Arguments),
                    waiter.Key,
                    waiter.Priority,
                    waiter.Since
                ),
                _holders
                    .Select(slot => new GitSchedulerRun(
                        slot.OperationId,
                        CommandLabel(slot.Arguments),
                        slot.Key,
                        slot.Priority,
                        slot.Since
                    ))
                    .ToList()
            );
        }
        foreach (var handler in LongWait?.GetInvocationList() ?? [])
        {
            try
            {
                ((Action<GitSchedulerWait>)handler)(wait);
            }
            catch (Exception)
            {
                // A host's handler must not break the scheduler's timer or the handlers after it.
            }
        }
        // A real timer can fire a little before the clock reads the full wait.
        var seconds = (long)Math.Max((_time.GetUtcNow() - wait.Waiter.Since).TotalSeconds, _longWait.TotalSeconds);
        var holders =
            wait.Holders.Count == 0
                ? "none"
                : string.Join("; ", wait.Holders.Select(run => Describe(run.OperationId, run.Command, run.Repository)));
        TraceWarning(
            $"git scheduler: {Describe(wait.Waiter.OperationId, wait.Waiter.Command, wait.Waiter.Repository)} has waited {seconds} s for a slot; holders: {holders}"
        );
    }

    // A host's trace listener that throws must not strand a counted slot or crash the timer thread.
    private static void TraceWarning(string message)
    {
        try
        {
            Trace.TraceWarning(message);
        }
        catch (Exception) { }
    }

    private static string Describe(string operationId, string command, string repository) =>
        $"{operationId} ({command}, {repository})";

    private void HandOut()
    {
        List<(Waiter Waiter, GitSlot Slot)>? admitted = null;
        lock (_gate)
        {
            // A copy: a lane that calls back into the scheduler, against its contract, must not break this loop.
            foreach (var waiter in _waiters.ToArray())
            {
                if (waiter.Request.Lane is not { } lane)
                    continue;
                try
                {
                    waiter.Priority = lane();
                }
                catch (Exception)
                {
                    // A lane that fails keeps its last priority; the run still gets a slot.
                }
            }
            _waiters.Sort(
                static (a, b) => a.Priority != b.Priority ? a.Priority.CompareTo(b.Priority) : a.Arrival.CompareTo(b.Arrival)
            );

            for (var index = 0; index < _waiters.Count && _holders.Count < GlobalLimit; )
            {
                var waiter = _waiters[index];
                if (!Fits(waiter))
                {
                    index++;
                    continue;
                }
                _waiters.RemoveAt(index);
                waiter.State = WaiterState.Admitted;
                var slot = new GitSlot(
                    this,
                    waiter.Request,
                    waiter.Key,
                    waiter.Priority,
                    _time.GetUtcNow(),
                    admittedInFlow: false
                );
                Count(slot, 1);
                (admitted ??= []).Add((waiter, slot));
            }
        }

        if (admitted is null)
            return;
        foreach (var (waiter, slot) in admitted)
        {
            waiter.Registration.Dispose();
            waiter.Timer?.Dispose();
            waiter.Completion.SetResult(slot);
        }
    }

    private bool Fits(Waiter waiter)
    {
        _repositories.TryGetValue(waiter.Key, out var repository);
        if (_holders.Count >= GlobalLimit || (repository?.Holders ?? 0) >= RepositoryLimit)
            return false;
        return waiter.Priority != GitPriority.Background
            || (_backgroundHolders < BackgroundGlobalLimit && (repository?.BackgroundHolders ?? 0) < BackgroundRepositoryLimit);
    }

    private void Count(GitSlot slot, int delta)
    {
        if (!_repositories.TryGetValue(slot.Key, out var repository))
            _repositories[slot.Key] = repository = new RepositoryHolders();
        if (delta > 0)
            _holders.Add(slot);
        else
            _holders.Remove(slot);
        repository.Holders += delta;
        if (slot.Priority == GitPriority.Background)
        {
            _backgroundHolders += delta;
            repository.BackgroundHolders += delta;
        }
        if (repository.Holders == 0)
            _repositories.Remove(slot.Key);
    }

    internal void Release(GitSlot slot)
    {
        lock (_gate)
            Count(slot, -1);
        HandOut();
    }

    private sealed class AmbientScope(GitPriority? previous) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                Ambient.Value = previous;
        }
    }

    private sealed class RepositoryHolders
    {
        public int Holders;
        public int BackgroundHolders;
    }

    private enum WaiterState
    {
        Queued,
        Admitted,
        Cancelled,
    }

    // State changes only under the scheduler's lock: an admission and a cancellation each claim a queued waiter, and
    // whichever comes second finds it claimed and does nothing.
    private sealed class Waiter(
        GitProcessScheduler owner,
        GitSlotRequest request,
        string key,
        GitPriority priority,
        CancellationToken token
    )
    {
        public readonly GitProcessScheduler Owner = owner;
        public readonly GitSlotRequest Request = request;
        public readonly TaskCompletionSource<GitSlot> Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly string Key = key;
        public readonly CancellationToken Token = token;
        public GitPriority Priority = priority;
        public long Arrival;
        public DateTimeOffset Since;
        public WaiterState State;
        public bool Reported;
        public CancellationTokenRegistration Registration;
        public ITimer? Timer;
    }
}

internal sealed record GitSlotRequest(
    string OperationId,
    string Repository,
    IReadOnlyList<string> Arguments,
    GitPriority? Priority,
    Func<GitPriority>? Lane
)
{
    public GitPriority? Priority { get; init; } =
        (Priority is null) == (Lane is null)
            ? throw new ArgumentException("A slot request names exactly one of a priority and a lane.", nameof(Priority))
            : Priority;
}

internal sealed class GitSlot : IDisposable
{
    private readonly GitProcessScheduler _scheduler;
    private int _released;

    internal GitSlot(
        GitProcessScheduler scheduler,
        GitSlotRequest request,
        string key,
        GitPriority priority,
        DateTimeOffset since,
        bool admittedInFlow
    )
    {
        _scheduler = scheduler;
        OperationId = request.OperationId;
        Arguments = request.Arguments;
        Key = key;
        Priority = priority;
        Since = since;
        AdmittedInFlow = admittedInFlow;
    }

    internal string OperationId { get; }

    internal IReadOnlyList<string> Arguments { get; }

    internal string Key { get; }

    internal GitPriority Priority { get; }

    internal DateTimeOffset Since { get; }

    internal bool AdmittedInFlow { get; }

    internal bool IsReleased => Volatile.Read(ref _released) == 1;

    internal GitProcessScheduler Scheduler => _scheduler;

    // Requests from this async flow are admitted at once while this slot is held.
    internal void MarkFlow() => GitProcessScheduler.MarkFlow(this);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _released, 1) == 0)
            _scheduler.Release(this);
    }
}
