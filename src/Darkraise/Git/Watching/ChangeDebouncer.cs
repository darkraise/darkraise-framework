namespace Darkraise.Git.Watching;

// Collects change kinds and reports them once the stream has been quiet for the debounce interval, so a
// checkout's thousands of events become one refresh. A stream that never goes quiet (a build writing into
// the work tree) still reports at least every MaxDelayFactor debounce intervals.
//
// Two locks: _gate guards the pending state and is held only briefly, so Add never waits for a report;
// _dispatch is held for a whole report and by Suppress and Dispose, so neither returns while a report is
// running and no report starts after either has returned. A report handler therefore must not block on a
// thread that is calling Suppress or Dispose. The report callback must not throw either, because it runs on a
// timer thread; RepositoryWatcher.Raise is where handler exceptions are caught.
internal sealed class ChangeDebouncer : IDisposable
{
    internal const int MaxDelayFactor = 10;

    // Below RepositoryWatcherOptions' default debounce, so with the defaults the write's Full is still pending
    // when the window closes.
    internal static readonly TimeSpan DefaultGraceWindow = TimeSpan.FromMilliseconds(250);

    private readonly object _gate = new();
    private readonly object _dispatch = new();
    private readonly TimeSpan _debounce;
    private readonly TimeSpan _maxDelay;
    private readonly TimeSpan _graceWindow;
    private readonly Action<RepositoryChangeKind> _report;
    private readonly TimeProvider _time;
    private readonly ITimer _timer;
    private readonly bool _reportFullAfterWrite;
    private readonly List<Suppression> _held = [];
    private RepositoryChangeKind _pending;
    private RepositoryChangeKind _suppressedKinds;
    private RepositoryChangeKind _graceKinds;
    private long _firstChange;
    private long _lastChange;
    private long _graceStart;
    private long? _runStart;
    private bool _graceOpen;
    private int _suppressions;
    private bool _disposed;

    public ChangeDebouncer(
        TimeSpan debounce,
        Action<RepositoryChangeKind> report,
        TimeSpan? graceWindow = null,
        TimeProvider? time = null,
        bool reportFullAfterWrite = true
    )
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(debounce, TimeSpan.Zero);
        ArgumentNullException.ThrowIfNull(report);
        var grace = graceWindow ?? DefaultGraceWindow;
        ArgumentOutOfRangeException.ThrowIfLessThan(grace, TimeSpan.Zero, nameof(graceWindow));

        _debounce = debounce;
        _maxDelay = debounce * MaxDelayFactor;
        _graceWindow = grace;
        _report = report;
        _reportFullAfterWrite = reportFullAfterWrite;
        _time = time ?? TimeProvider.System;
        _timer = _time.CreateTimer(
            static state => ((ChangeDebouncer)state!).OnTimer(),
            this,
            Timeout.InfiniteTimeSpan,
            Timeout.InfiniteTimeSpan
        );
    }

    public void Add(RepositoryChangeKind kinds) => Add(kinds, _time.GetTimestamp());

    // heardAt is the timestamp (on this debouncer's TimeProvider) of the event the change stands for; a source that held
    // it (the ignore filter, the overflow back-off) passes when it was heard. A change heard before the current run of
    // suppressions began is never the write's echo, as pending kinds are not (see Suppress).
    public void Add(RepositoryChangeKind kinds, long heardAt)
    {
        if (kinds == RepositoryChangeKind.None)
            return;
        lock (_gate)
        {
            if (_disposed)
                return;
            var beforeRun = heardAt < _runStart;
            if (_suppressions > 0)
            {
                if (beforeRun)
                    ObserveHeldOnly(kinds);
                else
                    ObserveHeld(kinds);
                return;
            }
            if (!beforeRun && IsLateEcho(kinds))
                return;
            Accumulate(kinds);
        }
    }

    // Kinds a write is known to have produced (an overflow's refresh, say) that no report should carry on their own.
    internal void Observe(RepositoryChangeKind kinds)
    {
        lock (_gate)
        {
            if (!_disposed && _suppressions > 0)
                ObserveHeld(kinds);
        }
    }

    // Called under _gate: only kinds some held suppression can echo join the echo set.
    private void ObserveHeld(RepositoryChangeKind kinds)
    {
        foreach (var held in _held)
            _suppressedKinds |= kinds & held.Echoes;
        ObserveHeldOnly(kinds);
    }

    // Called under _gate: the held suppressions observe the kinds, which stay out of the echo set.
    private void ObserveHeldOnly(RepositoryChangeKind kinds)
    {
        foreach (var held in _held)
            held.Observed |= kinds;
    }

    // Changes are dropped until every suppression is disposed; each suppression observes what it heard. Then one Full
    // change is reported, or with reportFullAfterWrite false nothing, since the writer refreshes what it observed. For
    // the grace window after that, a change made only of kinds heard meanwhile is taken for a late notice of the write
    // and folds into that Full (or is dropped); an outside edit of such a kind folds too, by design.
    public Suppression Suppress() => Suppress(~RepositoryChangeKind.None);

    // echoes: the kinds the write can produce; a kind heard while held that no held suppression can echo stays out of
    // the echo set, so an outside edit of it just after the write is still heard.
    public Suppression Suppress(RepositoryChangeKind echoes)
    {
        var suppression = new Suppression(this, echoes);
        lock (_dispatch)
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                if (_suppressions++ == 0)
                {
                    _suppressedKinds = RepositoryChangeKind.None;
                    _graceOpen = false;
                    _runStart = _time.GetTimestamp();
                }
                // Without the Full, kinds already pending would be lost: the writer refreshes them instead. They are
                // not the write's echoes, so they stay out of the echo set.
                if (!_reportFullAfterWrite)
                    suppression.Observed = _pending;
                _pending = RepositoryChangeKind.None;
                _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                _held.Add(suppression);
            }
        }
        return suppression;
    }

    public void Dispose()
    {
        lock (_dispatch)
        {
            lock (_gate)
            {
                if (_disposed)
                    return;
                _disposed = true;
                _pending = RepositoryChangeKind.None;
            }
        }
        _timer.Dispose();
    }

    private void EndSuppression(Suppression suppression)
    {
        lock (_gate)
        {
            _held.Remove(suppression);
            _suppressions--;
            if (_disposed || _suppressions > 0)
                return;
            _graceKinds = _suppressedKinds;
            _graceStart = _time.GetTimestamp();
            _graceOpen = true;
            if (_reportFullAfterWrite)
                Accumulate(RepositoryChangeKind.Full);
        }
    }

    // Called under _gate.
    private bool IsLateEcho(RepositoryChangeKind kinds) =>
        _graceOpen && _time.GetElapsedTime(_graceStart) < _graceWindow && (kinds & ~_graceKinds) == RepositoryChangeKind.None;

    // Called under _gate.
    private void Accumulate(RepositoryChangeKind kinds)
    {
        var now = _time.GetTimestamp();
        if (_pending == RepositoryChangeKind.None)
            _firstChange = now;
        _lastChange = now;
        _pending |= kinds;
        _timer.Change(DueTime(now), Timeout.InfiniteTimeSpan);
    }

    // Called under _gate: whichever comes first, a quiet debounce interval or the maximum delay.
    private TimeSpan DueTime(long now)
    {
        var quiet = _debounce - _time.GetElapsedTime(_lastChange, now);
        var deadline = _maxDelay - _time.GetElapsedTime(_firstChange, now);
        var due = quiet < deadline ? quiet : deadline;
        return due > TimeSpan.Zero ? due : TimeSpan.Zero;
    }

    private void OnTimer()
    {
        lock (_dispatch)
        {
            RepositoryChangeKind kinds;
            lock (_gate)
            {
                if (_disposed || _suppressions > 0 || _pending == RepositoryChangeKind.None)
                    return;

                // A callback queued before the latest change may fire early; wait out the rest of the interval.
                var due = DueTime(_time.GetTimestamp());
                if (due > TimeSpan.Zero)
                {
                    _timer.Change(due, Timeout.InfiniteTimeSpan);
                    return;
                }
                kinds = _pending;
                _pending = RepositoryChangeKind.None;
            }
            _report(kinds);
        }
    }

    internal sealed class Suppression(ChangeDebouncer owner, RepositoryChangeKind echoes) : IDisposable
    {
        private int _disposed;

        // The kinds the write can echo (see Suppress).
        public RepositoryChangeKind Echoes { get; } = echoes;

        // Every kind heard while held; final once disposed, because the owner stops adding to it under its lock.
        public RepositoryChangeKind Observed
        {
            get
            {
                lock (owner._gate)
                    return field;
            }
            internal set => field = value;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                owner.EndSuppression(this);
        }
    }
}
