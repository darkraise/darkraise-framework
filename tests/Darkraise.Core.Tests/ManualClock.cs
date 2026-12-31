using System.Diagnostics;

namespace Darkraise.Tests;

// Timestamps, wall time and timers on a clock the test moves, so a loaded machine's late timer callbacks never decide a
// result.
internal sealed class ManualClock : TimeProvider
{
    private static readonly DateTimeOffset Epoch = new(2026, 10, 16, 0, 0, 0, TimeSpan.Zero);

    // A context no caller's async locals reach, for a timer created while flow was suppressed.
    private static readonly ExecutionContext CleanContext = CaptureCleanContext();

    private readonly object _gate = new();
    private readonly List<ManualTimer> _timers = [];
    private readonly Queue<ManualTimer> _deferred = new();
    private long _now;
    private int _created;
    private Exception? _nextTimerFailure;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp()
    {
        lock (_gate)
            return _now;
    }

    public override DateTimeOffset GetUtcNow() => Epoch + Elapsed;

    // Where the clock stands; as with TimeProvider.System the machine's own zone unless a test names one.
    public TimeZoneInfo Zone { get; init; } = TimeZoneInfo.Local;

    public override TimeZoneInfo LocalTimeZone => Zone;

    public TimeSpan Elapsed => TimeSpan.FromTicks(GetTimestamp());

    // On a real clock a callback already queued when its timer is disposed still runs; this lets a test fire one.
    public bool FiresDisposedTimers { get; init; }

    // As TimeProvider.System does, each timer runs its callback under the execution context captured when it was
    // created, and under a clean one when flow was suppressed then; otherwise callbacks run in Advance's context.
    public bool CapturesExecutionContext { get; init; }

    // A real timer's callback runs some time after it falls due: with this set, Advance queues each callback that falls
    // due, and RunDeferred runs them later, with the clock standing wherever the test left it.
    public bool DefersCallbacks { get; init; }

    public void FailNextTimer(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        lock (_gate)
            _nextTimerFailure = exception;
    }

    public int Armed
    {
        get
        {
            lock (_gate)
                return _timers.Count;
        }
    }

    // How many timers were ever made: a test sees by it that the code under test waits once more.
    public int Created => Volatile.Read(ref _created);

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        lock (_gate)
        {
            if (_nextTimerFailure is { } failure)
            {
                _nextTimerFailure = null;
                throw failure;
            }
        }
        Interlocked.Increment(ref _created);
        var context = CapturesExecutionContext ? ExecutionContext.Capture() ?? CleanContext : null;
        var timer = new ManualTimer(this, callback, state, context);
        timer.Change(dueTime, period);
        return timer;
    }

    // Fires each timer that falls due on the way, in due order and on the calling thread, with the clock standing at
    // that timer's due time during its callback; a timer a callback re-arms fires again if it falls due before the end.
    public void Advance(TimeSpan duration)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(duration, TimeSpan.Zero);
        long target;
        lock (_gate)
            target = _now + duration.Ticks;
        while (true)
        {
            ManualTimer? next;
            lock (_gate)
            {
                next = _timers.Where(timer => timer.Due <= target).MinBy(timer => timer.Due);
                if (next is null)
                {
                    _now = target;
                    return;
                }
                _now = Math.Max(_now, next.Due);
                _timers.Remove(next);
                next.ScheduleNextPeriod();
                if (DefersCallbacks)
                {
                    _deferred.Enqueue(next);
                    continue;
                }
            }
            next.Fire();
        }
    }

    // Runs the callbacks Advance deferred, in due order, on the calling thread; a deferred callback runs even when its
    // timer was disposed after it fell due, as one already queued on a real clock does.
    public void RunDeferred()
    {
        while (true)
        {
            ManualTimer next;
            lock (_gate)
            {
                if (!_deferred.TryDequeue(out var queued))
                    return;
                next = queued;
            }
            next.Invoke();
        }
    }

    // Waits for a call blocked on another thread to arm a timer, so advancing cannot race it.
    public async Task AdvanceWhenArmedAsync(TimeSpan duration)
    {
        var waited = Stopwatch.StartNew();
        while (true)
        {
            lock (_gate)
            {
                if (_timers.Count > 0)
                    break;
            }
            // A hang bound only: inside a nested suite run under load the other thread can take seconds to arm.
            if (waited.Elapsed > TimeSpan.FromSeconds(30))
                throw new TimeoutException("No timer was armed.");
            await Task.Delay(1);
        }
        Advance(duration);
    }

    // Task.Delay arms its timer before it registers its token, so a cancellation between the two disposes the timer on
    // the delaying thread, some time after Cancel has returned.
    public async Task WaitUntilDisarmedAsync()
    {
        var waited = Stopwatch.StartNew();
        while (Armed > 0)
        {
            if (waited.Elapsed > TimeSpan.FromSeconds(30))
                throw new TimeoutException($"{Armed} timers are still armed.");
            await Task.Delay(1);
        }
    }

    // A thread started with flow suppressed inherits no context. Not Task.Run: waiting on it can run the delegate inline
    // on this thread, where suppressed flow makes Capture return null.
    private static ExecutionContext CaptureCleanContext()
    {
        ExecutionContext? clean = null;
        var thread = new Thread(() => clean = ExecutionContext.Capture());
        if (ExecutionContext.IsFlowSuppressed())
        {
            thread.Start();
        }
        else
        {
            using (ExecutionContext.SuppressFlow())
                thread.Start();
        }
        thread.Join();
        return clean ?? throw new InvalidOperationException("A fresh thread captured no execution context.");
    }

    private sealed class ManualTimer(ManualClock clock, TimerCallback callback, object? state, ExecutionContext? context) : ITimer
    {
        private bool _disposed;
        private TimeSpan _period = Timeout.InfiniteTimeSpan;

        public long Due { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (clock._gate)
            {
                if (_disposed)
                    return false;
                clock._timers.Remove(this);
                _period = period;
                if (dueTime == Timeout.InfiniteTimeSpan)
                    return true;
                Due = clock._now + dueTime.Ticks;
                clock._timers.Add(this);
            }
            return true;
        }

        // Called under the clock's gate, before the callback, so a callback's own Change replaces it.
        public void ScheduleNextPeriod()
        {
            if (_period == Timeout.InfiniteTimeSpan || _period <= TimeSpan.Zero)
                return;
            Due += _period.Ticks;
            clock._timers.Add(this);
        }

        // Advance fires outside the gate, so a timer disposed on another thread in between must not fire.
        public void Fire()
        {
            lock (clock._gate)
            {
                if (_disposed)
                    return;
            }
            Invoke();
        }

        public void Invoke()
        {
            if (context is null)
                callback(state);
            else
                ExecutionContext.Run(context, _ => callback(state), null);
        }

        public void Dispose()
        {
            if (clock.FiresDisposedTimers)
                return;
            lock (clock._gate)
            {
                _disposed = true;
                clock._timers.Remove(this);
            }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
