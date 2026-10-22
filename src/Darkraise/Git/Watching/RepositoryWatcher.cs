using System.Diagnostics;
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

    private readonly object _gate = new();
    private readonly RepositoryLayout _layout;
    private readonly RepositoryWatcherOptions _options;
    private readonly ChangeDebouncer _debouncer;
    private readonly List<FileSystemWatcher> _watchers = [];
    private Timer? _pollTimer;
    private GitDirSnapshot? _snapshot;
    private int _polling;
    private bool _started;
    private bool _disposed;

    public RepositoryWatcher(RepositoryLayout layout, RepositoryWatcherOptions? options = null)
        : this(layout, options, forcePolling: false) { }

    internal RepositoryWatcher(RepositoryLayout layout, RepositoryWatcherOptions? options, bool forcePolling)
    {
        ArgumentNullException.ThrowIfNull(layout);
        _layout = layout;
        _options = options ?? new RepositoryWatcherOptions();
        ArgumentOutOfRangeException.ThrowIfLessThan(_options.Debounce, TimeSpan.Zero, nameof(options));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(_options.Debounce, MaxDebounce, nameof(options));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_options.PollingInterval, TimeSpan.Zero, nameof(options));

        Roots = RepositoryChangeClassifier.WatchRoots(layout);
        UsesPolling = forcePolling || RepositoryChangeClassifier.RequiresPolling(layout);
        _debouncer = new ChangeDebouncer(_options.Debounce, Raise);
    }

    public event EventHandler<RepositoryChangedEventArgs>? Changed;

    internal IReadOnlyList<string> Roots { get; }

    internal bool UsesPolling { get; }

    public IDisposable SuppressDuringWrite() => _debouncer.Suppress();

    public void Start()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_started)
                return;

            if (UsesPolling)
            {
                _snapshot = GitDirSnapshot.Capture(_layout);
                _pollTimer = new Timer(
                    static state => ((RepositoryWatcher)state!).Poll(),
                    this,
                    _options.PollingInterval,
                    _options.PollingInterval
                );
                _started = true;
                return;
            }

            // All roots or none: a root that cannot be watched undoes the ones already started, so Start can be retried.
            try
            {
                foreach (var root in Roots)
                    _watchers.Add(CreateWatcher(root));
            }
            catch
            {
                foreach (var watcher in _watchers)
                    watcher.Dispose();
                _watchers.Clear();
                throw;
            }
            _started = true;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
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
        _debouncer.Dispose();
    }

    internal void NotifyForTest(string fullPath) => OnPath(fullPath);

    internal void OverflowForTest() => _debouncer.Add(RepositoryChangeKind.Full);

    private FileSystemWatcher CreateWatcher(string root)
    {
        var watcher = new FileSystemWatcher(root)
        {
            IncludeSubdirectories = true,
            InternalBufferSize = BufferSize,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
        };
        // A directory's own change notice only echoes a change to one of its entries, which is reported itself.
        watcher.Changed += (_, e) =>
        {
            if (!Directory.Exists(e.FullPath))
                OnPath(e.FullPath);
        };
        watcher.Created += (_, e) => OnPath(e.FullPath);
        watcher.Deleted += (_, e) => OnPath(e.FullPath);
        watcher.Renamed += (_, e) =>
        {
            OnPath(e.OldFullPath);
            OnPath(e.FullPath);
        };
        // A buffer overflow loses events, so everything must be re-read.
        watcher.Error += (_, _) => _debouncer.Add(RepositoryChangeKind.Full);
        watcher.EnableRaisingEvents = true;
        return watcher;
    }

    private void OnPath(string fullPath) => _debouncer.Add(RepositoryChangeClassifier.Classify(_layout, fullPath));

    // Network locations cannot report work-tree edits cheaply, so every poll asks for a status refresh too.
    private void Poll()
    {
        if (Interlocked.Exchange(ref _polling, 1) == 1)
            return;
        try
        {
            GitDirSnapshot? previous;
            lock (_gate)
            {
                if (_disposed)
                    return;
                previous = _snapshot;
            }
            var current = GitDirSnapshot.Capture(_layout);
            lock (_gate)
            {
                if (_disposed)
                    return;
                _snapshot = current;
            }
            var changed = previous is null ? RepositoryChangeKind.None : previous.Compare(current);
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
                Trace.TraceWarning($"RepositoryWatcher: a Changed handler threw: {exception}");
            }
        }
    }
}
