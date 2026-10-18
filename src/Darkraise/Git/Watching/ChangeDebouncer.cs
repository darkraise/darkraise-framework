using System.Diagnostics;

namespace Darkraise.Git.Watching;

// Collects change kinds and reports them once the stream has been quiet for the debounce interval, so a
// checkout's thousands of events become one refresh. A stream that never goes quiet (a build writing into
// the work tree) still reports at least every MaxDelayFactor debounce intervals.
//
// Two locks: _gate guards the pending state and is held only briefly, so Add never waits for a report;
// _dispatch is held for a whole report and by Suppress and Dispose, so neither returns while a report is
// running and no report starts after either has returned. A report handler therefore must not block on a
// thread that is calling Suppress or Dispose.
internal sealed class ChangeDebouncer : IDisposable
{
    internal const int MaxDelayFactor = 10;

    private readonly object _gate = new();
    private readonly object _dispatch = new();
    private readonly TimeSpan _debounce;
    private readonly TimeSpan _maxDelay;
    private readonly Action<RepositoryChangeKind> _report;
    private readonly Timer _timer;
    private RepositoryChangeKind _pending;
    private long _firstChange;
    private long _lastChange;
    private int _suppressions;
    private bool _disposed;

    public ChangeDebouncer(TimeSpan debounce, Action<RepositoryChangeKind> report)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(debounce, TimeSpan.Zero);
        ArgumentNullException.ThrowIfNull(report);

        _debounce = debounce;
        _maxDelay = debounce * MaxDelayFactor;
        _report = report;
        _timer = new Timer(static state => ((ChangeDebouncer)state!).OnTimer(), this, Timeout.Infinite, Timeout.Infinite);
    }

    public void Add(RepositoryChangeKind kinds)
    {
        if (kinds == RepositoryChangeKind.None)
            return;
        lock (_gate)
        {
            if (_disposed || _suppressions > 0)
                return;
            Accumulate(kinds);
        }
    }

    // Changes are dropped until every suppression is disposed; then one Full change is reported.
    public IDisposable Suppress()
    {
        lock (_dispatch)
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                _suppressions++;
                _pending = RepositoryChangeKind.None;
                _timer.Change(Timeout.Infinite, Timeout.Infinite);
            }
        }
        return new Suppression(this);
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

    private void EndSuppression()
    {
        lock (_gate)
        {
            _suppressions--;
            if (_disposed || _suppressions > 0)
                return;
            Accumulate(RepositoryChangeKind.Full);
        }
    }

    // Called under _gate.
    private void Accumulate(RepositoryChangeKind kinds)
    {
        var now = Stopwatch.GetTimestamp();
        if (_pending == RepositoryChangeKind.None)
            _firstChange = now;
        _lastChange = now;
        _pending |= kinds;
        _timer.Change(DueTime(now), Timeout.InfiniteTimeSpan);
    }

    // Called under _gate: whichever comes first, a quiet debounce interval or the maximum delay.
    private TimeSpan DueTime(long now)
    {
        var quiet = _debounce - Stopwatch.GetElapsedTime(_lastChange, now);
        var deadline = _maxDelay - Stopwatch.GetElapsedTime(_firstChange, now);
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
                var due = DueTime(Stopwatch.GetTimestamp());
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

    private sealed class Suppression(ChangeDebouncer owner) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                owner.EndSuppression();
        }
    }
}
