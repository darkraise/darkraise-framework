namespace Darkraise.Git.Execution;

public enum GitPriority
{
    Interactive,
    Visible,
    Background,
}

// Hands out git process slots by priority, then arrival, under a global and a per-repository limit. Background runs
// hold at most half of either limit, so a burst of background work always leaves room for runs the user waits on.
public sealed class GitProcessScheduler
{
    public const int DefaultGlobalLimit = 8;
    public const int DefaultRepositoryLimit = 4;

    private static readonly GitProcessScheduler SharedInstance = new();

    private static readonly StringComparer KeyComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, RepositoryHolders> _repositories = new(KeyComparer);
    private readonly List<Waiter> _waiters = [];
    private int _holders;
    private int _backgroundHolders;
    private long _arrivals;

    public GitProcessScheduler(int globalLimit = DefaultGlobalLimit, int repositoryLimit = DefaultRepositoryLimit)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(globalLimit, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(repositoryLimit, 1);
        GlobalLimit = globalLimit;
        RepositoryLimit = repositoryLimit;
    }

    public static GitProcessScheduler Shared => SharedInstance;

    internal int GlobalLimit { get; }

    internal int RepositoryLimit { get; }

    private int BackgroundGlobalLimit => Math.Max(1, GlobalLimit / 2);

    private int BackgroundRepositoryLimit => Math.Max(1, RepositoryLimit / 2);

    // Re-reads the priority of every queued run that follows a lane and admits what now fits.
    public void Refresh() => HandOut();

    internal static string NormalizeKey(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    internal Task<GitSlot> AcquireAsync(GitSlotRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (cancellationToken.IsCancellationRequested)
            return Task.FromCanceled<GitSlot>(cancellationToken);

        var key = NormalizeKey(request.Repository);
        var waiter = new Waiter(this, key, request.Priority ?? request.Lane!(), request.Lane, cancellationToken);
        // Registered before the waiter is queued, so a hand-out never sees a waiter whose registration is unset.
        waiter.Registration = cancellationToken.Register(static state => ((Waiter)state!).Owner.Cancel((Waiter)state!), waiter);
        lock (_gate)
        {
            if (waiter.State == WaiterState.Queued)
            {
                waiter.Arrival = _arrivals++;
                _waiters.Add(waiter);
            }
        }
        HandOut();
        return waiter.Completion.Task;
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
        waiter.Completion.TrySetCanceled(waiter.Token);
    }

    private void HandOut()
    {
        List<(Waiter Waiter, GitSlot Slot)>? admitted = null;
        lock (_gate)
        {
            foreach (var waiter in _waiters)
            {
                if (waiter.Lane is not { } lane)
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

            for (var index = 0; index < _waiters.Count && _holders < GlobalLimit; )
            {
                var waiter = _waiters[index];
                if (!Fits(waiter))
                {
                    index++;
                    continue;
                }
                _waiters.RemoveAt(index);
                waiter.State = WaiterState.Admitted;
                Count(waiter.Key, waiter.Priority, 1);
                (admitted ??= []).Add((waiter, new GitSlot(this, waiter.Key, waiter.Priority)));
            }
        }

        if (admitted is null)
            return;
        foreach (var (waiter, slot) in admitted)
        {
            waiter.Registration.Dispose();
            waiter.Completion.SetResult(slot);
        }
    }

    private bool Fits(Waiter waiter)
    {
        _repositories.TryGetValue(waiter.Key, out var repository);
        if (_holders >= GlobalLimit || (repository?.Holders ?? 0) >= RepositoryLimit)
            return false;
        return waiter.Priority != GitPriority.Background
            || (_backgroundHolders < BackgroundGlobalLimit && (repository?.BackgroundHolders ?? 0) < BackgroundRepositoryLimit);
    }

    private void Count(string key, GitPriority priority, int delta)
    {
        if (!_repositories.TryGetValue(key, out var repository))
            _repositories[key] = repository = new RepositoryHolders();
        _holders += delta;
        repository.Holders += delta;
        if (priority == GitPriority.Background)
        {
            _backgroundHolders += delta;
            repository.BackgroundHolders += delta;
        }
        if (repository.Holders == 0)
            _repositories.Remove(key);
    }

    internal void Release(GitSlot slot)
    {
        lock (_gate)
            Count(slot.Key, slot.Priority, -1);
        HandOut();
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
        string key,
        GitPriority priority,
        Func<GitPriority>? lane,
        CancellationToken token
    )
    {
        public readonly GitProcessScheduler Owner = owner;
        public readonly TaskCompletionSource<GitSlot> Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly string Key = key;
        public readonly Func<GitPriority>? Lane = lane;
        public readonly CancellationToken Token = token;
        public GitPriority Priority = priority;
        public long Arrival;
        public WaiterState State;
        public CancellationTokenRegistration Registration;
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

    internal GitSlot(GitProcessScheduler scheduler, string key, GitPriority priority)
    {
        _scheduler = scheduler;
        Key = key;
        Priority = priority;
    }

    internal string Key { get; }

    internal GitPriority Priority { get; }

    internal bool AdmittedInFlow { get; }

    internal bool IsReleased => Volatile.Read(ref _released) == 1;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _released, 1) == 0)
            _scheduler.Release(this);
    }
}
