namespace Darkraise.Git.Watching;

[Flags]
public enum RepositoryChangeKind
{
    None = 0,
    Refs = 1,
    Head = 2,
    Index = 4,
    WorkingTree = 8,
    Config = 16,
    OperationState = 32,
    Objects = 64,
    Full = 128,

    // Only refs under RepositoryWatcherOptions.PrivateRefPrefixes changed; Refs is not set for them.
    PrivateRefs = 256,
}

public sealed class RepositoryChangedEventArgs(RepositoryChangeKind kinds) : EventArgs
{
    public RepositoryChangeKind Kinds { get; } = kinds;
}

public sealed record RepositoryWatcherOptions
{
    public TimeSpan Debounce { get; init; } = TimeSpan.FromMilliseconds(300);

    public TimeSpan PollingInterval { get; init; } = TimeSpan.FromSeconds(5);

    // Each entry has the form "refs/<name>/". Polling mode cannot tell these refs apart and reports Refs.
    public IReadOnlyList<string> PrivateRefPrefixes { get; init; } = [];

    // Answers, per work-tree-relative path (a directory ending in '/'), whether events under it may be dropped; see
    // GitIgnoreCheck.Create. Null keeps today's work-tree filter (.git/ and .vs/ only).
    public Func<IReadOnlyList<string>, CancellationToken, Task<IReadOnlyList<bool>>>? IgnoreCheck { get; init; }

    // False: a write's end reports nothing, because its caller refreshes what the WriteSuppression observed.
    public bool ReportFullAfterWrite { get; init; } = true;
}

// Held by a caller while it writes to the repository; disposing it ends the write.
public sealed class WriteSuppression : IDisposable
{
    private readonly RepositoryWatcher _watcher;
    private readonly ChangeDebouncer.Suppression _suppression;
    private readonly int? _startGeneration;
    private readonly object _gate = new();
    private bool _ended;
    private bool _workTreeObserved;

    internal WriteSuppression(RepositoryWatcher watcher, ChangeDebouncer.Suppression suppression, int? startGeneration)
    {
        _watcher = watcher;
        _suppression = suppression;
        _startGeneration = startGeneration;
    }

    // Every kind the watcher heard while this was held; final once disposed.
    public RepositoryChangeKind Observed => _suppression.Observed;

    // Whether the work tree's watcher heard everything from this suppression's start to its end, so Observed is
    // complete for the work tree; final once disposed.
    public bool IsWorkTreeObserved
    {
        get
        {
            lock (_gate)
                return _ended ? _workTreeObserved : _watcher.IsWorkTreeObservedSince(_startGeneration);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_ended)
                return;
            _workTreeObserved = _watcher.IsWorkTreeObservedSince(_startGeneration);
            _ended = true;
        }
        _suppression.Dispose();
    }
}
