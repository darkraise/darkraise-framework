using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Darkraise.Remote;

// The clock of a phase or a round trip. Token is cancelled by the caller's token or when the limit has run out, whichever
// comes first, and that one alone is what a failure is reported as. The clock stands from Pause to Resume, while a callback
// of the application runs, so the time a person takes never counts; the caller's token still cancels then.
//
// A timer may call back early, late, or for a wait that a pause has ended, so OnTimer asks the clock and ends nothing
// before the limit has run out. How the deadline ends is decided once, under the lock. No token is cancelled and no
// registration is disposed under it: the first runs other code, the second waits for a callback that takes the lock.
[Experimental("DRREMOTE001")]
internal sealed class RemoteDeadline : IDisposable
{
    private enum State
    {
        Running,
        Expired,
        Cancelled,
        Disposed,
    }

    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _source = new();
    private readonly TimeSpan _limit;
    private readonly TimeProvider _time;
    private readonly CancellationToken _caller;
    private readonly CancellationTokenRegistration _registration;

    // Null without a limit.
    private readonly ITimer? _timer;

    // What was left of the limit when the clock last started, and when that was.
    private TimeSpan _left;
    private long _startedAt;
    private bool _paused;
    private volatile State _state;

    // What a timeout names. Both are written under the lock and only while the deadline runs, so whoever has seen that it
    // ran out reads what it was in then.
    private volatile RemotePhase _phase;
    private RemoteEndpoint? _endpoint;

    // Timeout.InfiniteTimeSpan is no limit. A caller's token that is cancelled already cancels Token here.
    public RemoteDeadline(
        TimeSpan limit,
        RemotePhase phase,
        RemoteEndpoint? endpoint,
        TimeProvider time,
        CancellationToken caller
    )
    {
        ArgumentNullException.ThrowIfNull(time);
        _limit = limit;
        _phase = phase;
        _endpoint = endpoint;
        _time = time;
        _caller = caller;
        if (limit != Timeout.InfiniteTimeSpan)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(limit, TimeSpan.Zero);
            _left = limit;
            // Set only once the field holds it, because OnTimer may set it again.
            _timer = time.CreateTimer(
                static state => ((RemoteDeadline)state!).OnTimer(),
                this,
                Timeout.InfiniteTimeSpan,
                Timeout.InfiniteTimeSpan
            );
            lock (_gate)
            {
                Start(_timer);
            }
        }

        _registration = caller.UnsafeRegister(static state => ((RemoteDeadline)state!).OnCallerCancelled(), this);
    }

    // The token of every step the deadline bounds. It stays usable after Dispose.
    public CancellationToken Token => _source.Token;

    // The limit has run out, and the caller had not cancelled before.
    public bool IsExpired => _state == State.Expired;

    // The phase a timeout names. Any thread may read it.
    public RemotePhase Phase => _phase;

    // The flow that the deadline bounds moves on what a timeout names, the phase and the host it is about, until the
    // deadline ends: a limit that ran out in one phase is not reported with the next.
    public void Enter(RemotePhase phase, RemoteEndpoint? endpoint)
    {
        lock (_gate)
        {
            if (_state == State.Running)
            {
                _phase = phase;
                _endpoint = endpoint;
            }
        }
    }

    // Around a callback of the application, never nested. The flow of a connect that did not wait for its callback may
    // still call Resume after Dispose: nothing starts again then.
    public void Pause()
    {
        lock (_gate)
        {
            if (_paused)
            {
                throw new InvalidOperationException("The clock is paused already.");
            }

            _paused = true;
            if (_timer is not null && _state == State.Running)
            {
                _left -= _time.GetElapsedTime(_startedAt);
                _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            }
        }
    }

    public void Resume()
    {
        lock (_gate)
        {
            if (!_paused)
            {
                throw new InvalidOperationException("The clock is not paused.");
            }

            _paused = false;
            if (_timer is not null && _state == State.Running)
            {
                Start(_timer);
            }
        }
    }

    // What a cancellation of Token is to the caller: the timeout when the limit ran out, else a cancellation that carries
    // the caller's token and not this one's. Only for a step that was given Token, never around a callback: a cancellation
    // that neither of the two asked for is somebody else's and comes back as it is.
    public Exception Translate(OperationCanceledException cancelled)
    {
        ArgumentNullException.ThrowIfNull(cancelled);
        switch (_state)
        {
            case State.Expired:
                RemotePhase phase = _phase;
                string connection = _endpoint is null ? "" : $" of the connection to {_endpoint}";
                string message = string.Create(
                    CultureInfo.InvariantCulture,
                    $"Timed out after {_limit.TotalSeconds:0.###} s in phase {phase}{connection}."
                );
                return new RemoteTimeoutException(message, _endpoint, cancelled) { Phase = phase };
            case State.Cancelled when cancelled.CancellationToken != _caller:
                return new OperationCanceledException(cancelled.Message, cancelled, _caller);
            default:
                return cancelled;
        }
    }

    // The source is not disposed: it holds no timer and no link, and a timer's callback that has passed the lock may still
    // be about to cancel it.
    public void Dispose()
    {
        lock (_gate)
        {
            if (_state == State.Running)
            {
                _state = State.Disposed;
            }
        }

        _timer?.Dispose();
        _registration.Dispose();
    }

    // Internal for a test, which has no clock that calls back early.
    internal void OnTimer()
    {
        lock (_gate)
        {
            if (_timer is null || _paused || _state != State.Running)
            {
                return;
            }

            TimeSpan left = _left - _time.GetElapsedTime(_startedAt);
            if (left > TimeSpan.Zero)
            {
                _timer.Change(left, Timeout.InfiniteTimeSpan);
                return;
            }

            _state = State.Expired;
        }

        Cancel();
    }

    private void OnCallerCancelled()
    {
        lock (_gate)
        {
            if (_state != State.Running)
            {
                return;
            }

            _state = State.Cancelled;
            _timer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        Cancel();
    }

    // Under the lock. A pause may have begun after the limit, before the timer called back: nothing is left then, and the
    // timer refuses a negative time or takes it for an infinite one.
    private void Start(ITimer timer)
    {
        _startedAt = _time.GetTimestamp();
        timer.Change(_left > TimeSpan.Zero ? _left : TimeSpan.Zero, Timeout.InfiniteTimeSpan);
    }

    private void Cancel()
    {
        try
        {
            _source.Cancel();
        }
        catch (AggregateException)
        {
            // What a registration on Token threw. All of them have run, and on a timer's thread it would end the process.
        }
    }
}
