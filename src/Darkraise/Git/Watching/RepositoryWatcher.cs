using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Git.Watching;

// Raises Changed on a thread-pool thread; handlers marshal to their own thread and must not block on a
// thread that is calling SuppressDuringWrite or Dispose (see ChangeDebouncer). A handler that throws is
// traced and otherwise ignored, because an exception on the timer thread would end the process.
public sealed class RepositoryWatcher : IDisposable
{
    private const int BufferSize = 64 * 1024;

    // ChangeDebouncer arms a Timer with up to one debounce interval, and Timer.Change refuses due times past
    // about 49.7 days; int.MaxValue milliseconds stays inside that.
    private static readonly TimeSpan MaxDebounce = TimeSpan.FromMilliseconds(int.MaxValue);

    // A work tree that keeps overflowing (a build writing thousands of files) would otherwise ask for a status read per
    // burst; the gap between those reads doubles up to the maximum and starts again after a quiet minute.
    internal static readonly TimeSpan OverflowGapStart = TimeSpan.FromSeconds(3);
    internal static readonly TimeSpan OverflowGapMax = TimeSpan.FromSeconds(30);
    internal static readonly TimeSpan OverflowQuietReset = TimeSpan.FromSeconds(60);

    private readonly object _gate = new();
    private readonly RepositoryLayout _layout;
    private readonly RepositoryWatcherOptions _options;
    private readonly ChangeDebouncer _debouncer;
    private readonly TimeProvider _time;
    private readonly WatcherTrace _trace;
    private readonly object _backoffGate = new();
    private readonly ITimer _backoffTimer;
    private TimeSpan _overflowGap = OverflowGapStart;
    private bool _gapOpen;
    private long? _lastOverflow;

    // When the first overflow the open gap holds came, which its release reports as heard; _lastOverflow is the newest.
    private long? _firstHeldOverflow;
    private bool _overflowHeld;
    private bool _backoffStopped;
    private readonly string[] _privateRefPrefixes;
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly IgnoreFilter? _ignoreFilter;
    private int _workTreePathsKept;
    private int _overflows;
    private int _restarts;
    private ITimer? _pollTimer;
    private GitDirSnapshot? _snapshot;
    private int _polling;
    private volatile bool _pollingPaused;
    private int _snapshots;
    private Exception? _restartFailureForTest;
    private int _workTreeGitPathsDropped;
    private int _workTreeGitPathsClassified;
    private int _workTreeGeneration;
    private bool _started;
    private bool _disposed;

    public RepositoryWatcher(RepositoryLayout layout, RepositoryWatcherOptions? options = null)
        : this(layout, options, forcePolling: false, TimeProvider.System) { }

    internal RepositoryWatcher(
        RepositoryLayout layout,
        RepositoryWatcherOptions? options,
        bool forcePolling,
        TimeProvider? time = null
    )
    {
        ArgumentNullException.ThrowIfNull(layout);
        _layout = layout;
        _options = options ?? new RepositoryWatcherOptions();
        ArgumentOutOfRangeException.ThrowIfLessThan(_options.Debounce, TimeSpan.Zero, nameof(options));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(_options.Debounce, MaxDebounce, nameof(options));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_options.PollingInterval, TimeSpan.Zero, nameof(options));
        ArgumentNullException.ThrowIfNull(_options.PrivateRefPrefixes, nameof(options));
        foreach (var prefix in _options.PrivateRefPrefixes)
        {
            if (!IsRefPrefix(prefix))
                throw new ArgumentException(
                    $"A private ref prefix must have the form 'refs/<name>/', not '{prefix}'.",
                    nameof(options)
                );
        }
        _privateRefPrefixes = [.. _options.PrivateRefPrefixes];

        Roots = RepositoryChangeClassifier.WatchRoots(layout);
        UsesPolling = forcePolling || RepositoryChangeClassifier.RequiresPolling(layout);
        _time = time ?? TimeProvider.System;
        _trace = new WatcherTrace(_time, layout.WorkTree ?? layout.GitDir);
        _debouncer = new ChangeDebouncer(
            _options.Debounce,
            Raise,
            time: _time,
            reportFullAfterWrite: _options.ReportFullAfterWrite
        );
        if (_options.IgnoreCheck is { } check && layout.WorkTree is { } workTree)
            _ignoreFilter = new IgnoreFilter(workTree, check, _time, _trace, (_, heardAt) => KeepWorkTreePath(heardAt));
        _backoffTimer = _time.CreateTimer(
            static state => ((RepositoryWatcher)state!).OnGapEnd(),
            this,
            Timeout.InfiniteTimeSpan,
            Timeout.InfiniteTimeSpan
        );
    }

    public event EventHandler<RepositoryChangedEventArgs>? Changed;

    internal IReadOnlyList<WatchRoot> Roots { get; }

    internal bool UsesPolling { get; }

    // A host pauses polling while nothing it shows needs it. Resuming only re-arms the timer, so the next poll runs at
    // once on the timer's thread and never on the caller's.
    public bool PollingPaused
    {
        get => _pollingPaused;
        set
        {
            lock (_gate)
            {
                var resumed = _pollingPaused && !value;
                _pollingPaused = value;
                if (resumed)
                    _pollTimer?.Change(TimeSpan.Zero, _options.PollingInterval);
            }
        }
    }

    internal int SnapshotsForTest => Volatile.Read(ref _snapshots);

    internal Action? CaptureHookForTest { get; set; }

    public WriteSuppression SuppressDuringWrite() => SuppressDuringWrite(touchesWorkTree: true);

    // touchesWorkTree false: the write (a fetch, say) writes no work-tree file, so a work-tree change heard while it is
    // held is still Observed but is never taken for its echo, and an outside work-tree edit just after it is reported.
    public WriteSuppression SuppressDuringWrite(bool touchesWorkTree)
    {
        var echoes = touchesWorkTree ? ~RepositoryChangeKind.None : ~RepositoryChangeKind.WorkingTree;
        // Read before the suppression starts, so an error in between makes the write's work tree unobserved.
        var generation = WorkTreeLiveGeneration();
        return new WriteSuppression(this, _debouncer.Suppress(echoes), generation);
    }

    internal bool IsWorkTreeObservedSince(int? startGeneration) =>
        _layout.WorkTree is null || (startGeneration is { } start && WorkTreeLiveGeneration() == start);

    // The work tree root's generation while a live watcher hears it, else null.
    private int? WorkTreeLiveGeneration()
    {
        lock (_gate)
        {
            if (!_started || _disposed || UsesPolling || _layout.WorkTree is null)
                return null;
            var root = Roots.First(item => item.Kind == WatchRootKind.WorkTree).Path;
            return _watchers.Exists(watcher => watcher.Path == root) ? _workTreeGeneration : null;
        }
    }

    // A host that changed what git ignores in a way the watcher cannot see (a global excludes file, say) asks for every
    // ignore verdict to be checked again.
    public void ClearIgnoreCache() => ClearIgnoreCache("host");

    public void Start()
    {
        if (UsesPolling)
        {
            StartPolling();
            return;
        }
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_started)
                return;

            // All roots or none: a root that cannot be watched undoes the ones already started, so Start can be retried.
            var current = default(WatchRoot);
            try
            {
                foreach (var root in Roots)
                {
                    current = root;
                    _watchers.Add(CreateWatcher(root));
                }
            }
            catch (Exception exception)
            {
                _trace.Note("start", $"root {current.Path} could not be watched: {exception.Message}");
                foreach (var watcher in _watchers)
                    watcher.Dispose();
                _watchers.Clear();
                throw;
            }
            _started = true;
        }
    }

    // The capture reads files, so it runs outside _gate, which callers on the UI thread take; a Start or Dispose that
    // won the race meanwhile leaves this one's snapshot unused and makes no second timer.
    private void StartPolling()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_started)
                return;
        }
        var snapshot = CaptureSnapshot();
        lock (_gate)
        {
            if (_disposed || _started)
                return;
            _snapshot = snapshot;
            _pollTimer = CreatePollTimer();
            _started = true;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (!_disposed)
            {
                _disposed = true;
                foreach (var watcher in _watchers)
                {
                    watcher.EnableRaisingEvents = false;
                    watcher.Dispose();
                }
                _watchers.Clear();
                _pollTimer?.Dispose();
                _pollTimer = null;
            }
        }
        _ignoreFilter?.Dispose();
        lock (_backoffGate)
        {
            _backoffStopped = true;
            _overflowHeld = false;
            _firstHeldOverflow = null;
            _backoffTimer.Dispose();
        }
        // Every call, not only the first, waits here for a running report, so no Dispose returns before it ends.
        _debouncer.Dispose();
    }

    // Routes the path to the root a live watcher would hear it on: the git dir's or common dir's root, else the work
    // tree's (a bare repository has none, so its git root).
    internal void NotifyForTest(string fullPath)
    {
        var underGit =
            RepositoryChangeClassifier.Contains(_layout.GitDir, fullPath)
            || RepositoryChangeClassifier.Contains(_layout.CommonDir, fullPath);
        var kind = underGit || _layout.WorkTree is null ? WatchRootKind.Git : WatchRootKind.WorkTree;
        OnPath(Roots.First(item => item.Kind == kind), fullPath);
    }

    internal int WorkTreeGitPathsDroppedForTest => Volatile.Read(ref _workTreeGitPathsDropped);

    internal int WorkTreeGitPathsClassifiedForTest => Volatile.Read(ref _workTreeGitPathsClassified);

    internal IgnoreFilter? IgnoreFilterForTest => _ignoreFilter;

    internal int WorkTreePathsKeptForTest => Volatile.Read(ref _workTreePathsKept);

    internal int OverflowsForTest => Volatile.Read(ref _overflows);

    // Restarts that have run to their end, catch-up notice included.
    internal int RestartsForTest => Volatile.Read(ref _restarts);

    internal IReadOnlyList<FileSystemWatcher> WatchersForTest
    {
        get
        {
            lock (_gate)
                return [.. _watchers];
        }
    }

    internal void OverflowForTest(string root) =>
        OnError(RootForTest(root), WatcherForTest(root), new InternalBufferOverflowException());

    internal void TerminalErrorForTest(string root)
    {
        var failed = WatcherForTest(root);
        // FileSystemWatcher stops raising events after any error but a buffer overflow.
        failed.EnableRaisingEvents = false;
        OnError(RootForTest(root), failed, new IOException("simulated terminal watcher error"));
    }

    // Makes every later restart fail with this exception, as for a root that no longer exists.
    internal void FailRestartForTest(Exception failure) => _restartFailureForTest = failure;

    private WatchRoot RootForTest(string root) => Roots.Single(item => item.Path == root);

    private FileSystemWatcher WatcherForTest(string root)
    {
        lock (_gate)
            return _watchers.Single(watcher => watcher.Path == root);
    }

    private FileSystemWatcher CreateWatcher(WatchRoot root)
    {
        var watcher = new FileSystemWatcher(root.Path)
        {
            IncludeSubdirectories = true,
            InternalBufferSize = BufferSize,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
        };
        // A directory's own change notice only echoes a change to one of its entries, which is reported itself.
        watcher.Changed += (_, e) =>
        {
            if (IsWorkTreeGitPath(root, e.FullPath) || !Directory.Exists(e.FullPath))
                OnPath(root, e.FullPath);
        };
        watcher.Created += (_, e) => OnPath(root, e.FullPath);
        watcher.Deleted += (_, e) => OnPath(root, e.FullPath);
        watcher.Renamed += (_, e) =>
        {
            OnPath(root, e.OldFullPath);
            OnPath(root, e.FullPath);
        };
        watcher.Error += (_, e) => OnError(root, watcher, e.GetException());
        watcher.EnableRaisingEvents = true;
        return watcher;
    }

    // The work tree's root also hears its own .git directory, which the git root reports already.
    private void OnPath(WatchRoot root, string fullPath)
    {
        if (IsWorkTreeGitPath(root, fullPath))
        {
            Interlocked.Increment(ref _workTreeGitPathsDropped);
            return;
        }
        if (IsWorkTreeGitPath(root, fullPath))
            Interlocked.Increment(ref _workTreeGitPathsClassified);
        var kind = RepositoryChangeClassifier.Classify(_layout, fullPath, _privateRefPrefixes);
        if (root.Kind == WatchRootKind.WorkTree)
        {
            if (kind == RepositoryChangeKind.None)
                return;
            // A .gitignore edit changes verdicts, so it clears what was cached and is reported unfiltered, unless a cached
            // ignored ancestor means git never reads it.
            var gitignore = Path.GetFileName(fullPath).Equals(".gitignore", StringComparison.Ordinal);
            if (_ignoreFilter is not null && !gitignore)
            {
                _ignoreFilter.Offer(fullPath);
                return;
            }
            if (gitignore)
            {
                if (_ignoreFilter is not null && _ignoreFilter.IsUnderDroppedDirectory(fullPath))
                    return;
                ClearIgnoreCache(".gitignore");
            }
            KeepWorkTreePath(_time.GetTimestamp());
            return;
        }
        if (IsInfoExclude(fullPath))
            ClearIgnoreCache("info/exclude");
        ClearIgnoreCacheFor(kind);
        _debouncer.Add(kind);
    }

    private void KeepWorkTreePath(long heardAt)
    {
        Interlocked.Increment(ref _workTreePathsKept);
        _debouncer.Add(RepositoryChangeKind.WorkingTree, heardAt);
    }

    private bool IsInfoExclude(string fullPath) =>
        RepositoryChangeClassifier.Contains(Path.Combine(_layout.GitDir, "info", "exclude"), fullPath)
        || RepositoryChangeClassifier.Contains(Path.Combine(_layout.CommonDir, "info", "exclude"), fullPath);

    private void ClearIgnoreCacheFor(RepositoryChangeKind kind)
    {
        if ((kind & RepositoryChangeKind.Config) != 0)
            ClearIgnoreCache("config");
        else if ((kind & RepositoryChangeKind.Index) != 0)
            ClearIgnoreCache("index");
    }

    private void ClearIgnoreCache(string cause) => _ignoreFilter?.Clear(cause);

    private static bool IsWorkTreeGitPath(WatchRoot root, string fullPath) =>
        root.Kind == WatchRootKind.WorkTree && RepositoryChangeClassifier.Contains(Path.Combine(root.Path, ".git"), fullPath);

    private static RepositoryChangeKind RefreshKind(WatchRoot root) =>
        root.Kind == WatchRootKind.WorkTree ? RepositoryChangeKind.WorkingTree : RepositoryChangeKind.Full;

    private static bool IsRefPrefix(string? prefix) =>
        prefix is { Length: > 5 }
        && prefix.StartsWith("refs/", StringComparison.Ordinal)
        && prefix.EndsWith('/')
        && !prefix.Contains('\\')
        && !prefix.Contains("//", StringComparison.Ordinal);

    // A buffer overflow loses events, so everything the root covers must be re-read: the work tree's status, or for
    // a git root everything. Any other error has also stopped the watcher for good, so that root gets a new one before
    // the refresh is asked for. The restart disposes the failed watcher, so it runs on the thread pool rather than
    // inside that watcher's own callback.
    private void OnError(WatchRoot root, FileSystemWatcher failed, Exception exception)
    {
        if (exception is InternalBufferOverflowException)
        {
            Interlocked.Increment(ref _overflows);
            ClearIgnoreCache("overflow");
            // A write must learn of the overflow now: the back-off may hold its report until after the write ends.
            _debouncer.Observe(RefreshKind(root));
            if (root.Kind == WatchRootKind.WorkTree)
                OnWorkTreeOverflow();
            else
                _debouncer.Add(RepositoryChangeKind.Full);
            return;
        }
        if (root.Kind == WatchRootKind.WorkTree)
        {
            lock (_gate)
                _workTreeGeneration++;
        }
        ThreadPool.QueueUserWorkItem(_ =>
        {
            if (Restart(root, failed))
            {
                ClearIgnoreCache("restart");
                _debouncer.Add(RefreshKind(root));
            }
            Interlocked.Increment(ref _restarts);
        });
    }

    private bool Restart(WatchRoot root, FileSystemWatcher failed)
    {
        bool needsSnapshot;
        lock (_gate)
        {
            var index = _watchers.IndexOf(failed);
            if (_disposed || index < 0)
                return false;
            if (root.Kind == WatchRootKind.WorkTree)
                _workTreeGeneration++;
            failed.Dispose();
            try
            {
                _watchers[index] = _restartFailureForTest is { } failure ? throw failure : CreateWatcher(root);
                return true;
            }
            catch (Exception exception)
            {
                // This runs on a thread-pool thread, where an escaping exception would end the process. A root
                // that cannot be watched again (the repository was deleted, the share dropped, the system ran
                // out of watches) is polled from now on; Capture swallows read errors, so nothing escapes here.
                _watchers.RemoveAt(index);
                _trace.Note("polling", $"root {root.Path} fell back to polling: {exception.Message}");
                needsSnapshot = _snapshot is null;
            }
        }
        // Outside _gate: the capture reads files just when a dropped share stalls reads (see StartPolling).
        var snapshot = needsSnapshot ? CaptureSnapshot() : null;
        lock (_gate)
        {
            if (_disposed)
                return false;
            _snapshot ??= snapshot;
            _pollTimer ??= CreatePollTimer();
            return true;
        }
    }

    private ITimer CreatePollTimer() =>
        _time.CreateTimer(
            static state => ((RepositoryWatcher)state!).Poll(),
            this,
            _options.PollingInterval,
            _options.PollingInterval
        );

    // The first overflow of a free gap is reported at once and opens a gap; later ones fold into one report released
    // when the gap ends, and that release opens a gap twice as long.
    private void OnWorkTreeOverflow()
    {
        bool forward;
        TimeSpan gap;
        lock (_backoffGate)
        {
            if (_backoffStopped)
                return;
            var now = _time.GetTimestamp();
            if (_lastOverflow is { } last && _time.GetElapsedTime(last, now) > OverflowQuietReset)
                _overflowGap = OverflowGapStart;
            _lastOverflow = now;
            gap = _overflowGap;
            // Only the gap's timer ends it: an overflow that comes after the gap's end but before a late callback runs
            // still belongs to that gap, or it would be reported early and released again by the callback.
            forward = !_gapOpen;
            if (forward)
            {
                OpenGap();
            }
            else
            {
                if (!_overflowHeld)
                    _firstHeldOverflow = now;
                _overflowHeld = true;
            }
        }
        if (forward)
            _debouncer.Add(RepositoryChangeKind.WorkingTree);
        else
            _trace.Note("backoff-hold", $"overflow back-off: holding for {(int)gap.TotalSeconds} s");
    }

    private void OnGapEnd()
    {
        TimeSpan released;
        long heardAt;
        lock (_backoffGate)
        {
            if (_backoffStopped)
                return;
            if (!_overflowHeld)
            {
                _gapOpen = false;
                return;
            }
            _overflowHeld = false;
            heardAt = _firstHeldOverflow ?? _time.GetTimestamp();
            _firstHeldOverflow = null;
            released = _overflowGap;
            var doubled = _overflowGap * 2;
            _overflowGap = doubled > OverflowGapMax ? OverflowGapMax : doubled;
            OpenGap();
        }
        _debouncer.Add(RepositoryChangeKind.WorkingTree, heardAt);
        _trace.Note("backoff-release", $"overflow back-off: released after {(int)released.TotalSeconds} s");
    }

    private void OpenGap()
    {
        _gapOpen = true;
        _backoffTimer.Change(_overflowGap, Timeout.InfiniteTimeSpan);
    }

    private GitDirSnapshot CaptureSnapshot()
    {
        CaptureHookForTest?.Invoke();
        Interlocked.Increment(ref _snapshots);
        return GitDirSnapshot.Capture(_layout);
    }

    // Network locations and roots that lost their watcher cannot report work-tree edits cheaply, so every poll
    // asks for a status refresh too.
    private void Poll()
    {
        if (_pollingPaused || Interlocked.Exchange(ref _polling, 1) == 1)
            return;
        try
        {
            // A deleted repository stays quiet: its watcher, if it had one, already asked for its one Full.
            if (!Directory.Exists(_layout.GitDir))
                return;
            GitDirSnapshot? previous;
            lock (_gate)
            {
                if (_disposed)
                    return;
                previous = _snapshot;
            }
            var current = CaptureSnapshot();
            lock (_gate)
            {
                if (_disposed)
                    return;
                _snapshot = current;
            }
            var changed = previous is null ? RepositoryChangeKind.None : previous.Compare(current);
            ClearIgnoreCacheFor(changed);
            _debouncer.Add(changed | RepositoryChangeKind.WorkingTree);
        }
        finally
        {
            Volatile.Write(ref _polling, 0);
        }
    }

    // Each handler is called on its own, so one that throws neither ends the process nor starves the others.
    private void Raise(RepositoryChangeKind kinds)
    {
        if (Changed is not { } changed)
            return;
        var args = new RepositoryChangedEventArgs(kinds);
        foreach (var handler in changed.GetInvocationList())
        {
            try
            {
                ((EventHandler<RepositoryChangedEventArgs>)handler)(this, args);
            }
            catch (Exception exception)
            {
                // See the class comment: the watcher must outlive a failing handler.
                GitTrace.Warning($"RepositoryWatcher: a Changed handler threw: {exception}");
            }
        }
    }
}
