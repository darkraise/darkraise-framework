using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.SqlServer.Protocol;

namespace Darkraise.Data.Drivers.SqlServer;

// The timeout and token of the request in flight on a connection (spec §3.4 Timeout and cancellation). Each wait for the
// server (a socket read, or one packet's write) arms them and ending the wait disarms them, so a caller's pause between
// reads never counts and nothing fires for a request that is not waiting. When one fires during a read, ATTENTION goes
// out on the same connection; during a write, the request's writer ends the message with IGNORE at the next packet
// boundary and sends ATTENTION behind it. From then on every wait is bounded by Cancellation Timeout, past which the
// socket is closed, until the DONE that carries Attention is read.
[Experimental("DRDATA001")]
internal sealed class Attention : IReadWait, IDisposable
{
    private readonly SqlServerConnection _connection;
    private readonly Lock _gate = new();
    private Timer? _timer;
    private TimeSpan _timeout = Timeout.InfiniteTimeSpan;
    private long _deadline;

    // The bound on the wait for the acknowledgement once fired; long.MaxValue for none.
    private long _ackDeadline;
    private bool _active;
    private bool _waiting;
    private bool _writing;
    private volatile bool _fired;
    private bool _sent;
    private bool _byToken;
    private bool _acknowledged;

    // The ATTENTION write Fire started on a thread of its own, kept across Begin until a request sees it finished.
    private Task? _send;
    private CancellationToken _token;
    private CancellationTokenRegistration _registration;

    public Attention(SqlServerConnection connection) => _connection = connection;

    // A timeout or the token fired for the request in flight; read without the lock on the read path.
    public bool Fired => _fired;

    public bool Acknowledged
    {
        get
        {
            lock (_gate)
            {
                return _acknowledged;
            }
        }
    }

    // Starts a request; timeout is Timeout.InfiniteTimeSpan for none.
    public void Begin(TimeSpan timeout)
    {
        lock (_gate)
        {
            _active = true;
            _timeout = timeout;
            _fired = false;
            _sent = false;
            _byToken = false;
            _acknowledged = false;
            _ackDeadline = 0;
            _token = default;
        }
    }

    // The request's response has been read to its end, or the connection broke.
    public void End()
    {
        lock (_gate)
        {
            _active = false;
            _timer?.Change(Timeout.Infinite, Timeout.Infinite);
        }
    }

    public void ArmRead(CancellationToken cancellationToken) => Arm(writing: false, cancellationToken);

    public void ArmWrite(CancellationToken cancellationToken) => Arm(writing: true, cancellationToken);

    // Disposing the registration waits for a token callback already running, so after this nothing fires for the wait.
    public void Disarm()
    {
        _registration.Dispose();
        _registration = default;
        lock (_gate)
        {
            _waiting = false;
            _writing = false;
            _timer?.Change(Timeout.Infinite, Timeout.Infinite);
        }
    }

    // The DONE carrying Attention was read: the server has stopped the request.
    public void Acknowledge()
    {
        lock (_gate)
        {
            _acknowledged = true;
        }
    }

    // Whether the request's writer still owes ATTENTION: it fired while a packet was being written. Marks it sent.
    public bool TakeUnsent()
    {
        lock (_gate)
        {
            if (!_fired || _sent)
            {
                return false;
            }

            _sent = true;
            return true;
        }
    }

    // What the caller sees once the attention was acknowledged: the timeout or the cancellation it asked for. With
    // outcomeUnknown (a caller statement finished outside any transaction) a replay could apply it twice; the token's
    // exception carries that through a DatabaseConnectionException inner exception, and the connection stays usable.
    // Without finishedSeen the statement is only possible: the text may hide it.
    public Exception Outcome(bool outcomeUnknown, bool finishedSeen = true)
    {
        lock (_gate)
        {
            if (_byToken)
            {
                DatabaseConnectionException? inner = outcomeUnknown
                    ? new DatabaseConnectionException(
                        finishedSeen
                            ? "A statement finished outside any transaction before the cancellation reached the server, so its work stands."
                            : "The text ran outside any transaction, so what it wrote before the cancellation reached the server, if anything, stands.",
                        isTransient: false,
                        outcomeUnknown: true
                    )
                    : null;
                return new OperationCanceledException("The command was cancelled; the server stopped it.", inner, _token);
            }

            return new DatabaseTimeoutException(
                !outcomeUnknown ? "The command did not finish within its timeout; the server stopped it."
                    : finishedSeen
                        ? "The command did not finish within its timeout; the server stopped it after a statement finished outside any transaction, so that statement's work stands."
                    : "The command did not finish within its timeout; the server stopped it. The text ran outside any transaction, so what it wrote before that, if anything, stands.",
                isTransient: false,
                outcomeUnknown: outcomeUnknown
            );
        }
    }

    // A read or write failed after the attention fired: the server did not acknowledge it within Cancellation Timeout,
    // or the socket broke, and the connection is closed. A request whose message was never completed applied nothing.
    public Exception? Failed(Exception failure, bool messageCompleted)
    {
        lock (_gate)
        {
            if (!_fired)
            {
                return null;
            }

            var broken = new DatabaseConnectionException(
                messageCompleted
                    ? "The server did not acknowledge the attention within the Cancellation Timeout; the connection is closed."
                    : "The request could not be written within its timeout; the connection is closed.",
                isTransient: false,
                outcomeUnknown: messageCompleted,
                failure
            );
            return _byToken
                ? new OperationCanceledException("The command was cancelled; the connection is closed.", broken, _token)
                : new DatabaseTimeoutException(
                    messageCompleted
                        ? "The command did not finish within its timeout, nor within the Cancellation Timeout after the attention; the connection is closed."
                        : "The request could not be written within the command timeout; the connection is closed.",
                    isTransient: false,
                    outcomeUnknown: messageCompleted,
                    broken
                );
        }
    }

    public void Dispose()
    {
        _registration.Dispose();
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
        }
    }

    private void Arm(bool writing, CancellationToken cancellationToken)
    {
        bool abort = false;
        lock (_gate)
        {
            if (!_active)
            {
                return;
            }

            _waiting = !writing;
            _writing = writing;
            if (_fired)
            {
                if (_ackDeadline != long.MaxValue)
                {
                    long remaining = _ackDeadline - Stopwatch.GetTimestamp();
                    abort = remaining <= 0;
                    if (!abort)
                    {
                        Timer().Change(ToSpan(remaining), Timeout.InfiniteTimeSpan);
                    }
                }
            }
            else
            {
                _token = cancellationToken;
                if (_timeout != Timeout.InfiniteTimeSpan)
                {
                    _deadline = Stopwatch.GetTimestamp() + ToStopwatch(_timeout);
                    Timer().Change(_timeout, Timeout.InfiniteTimeSpan);
                }
            }
        }

        if (abort)
        {
            _connection.Abort();
            return;
        }

        if (!_fired && cancellationToken.CanBeCanceled)
        {
            _registration = cancellationToken.UnsafeRegister(static state => ((Attention)state!).Fire(byToken: true), this);
        }
    }

    // A timer may call back a little early, or late for a wait that already ended: only a wait past its deadline acts,
    // and an early call sets the timer again for the rest.
    private void OnTimer()
    {
        bool abort;
        lock (_gate)
        {
            if (!_active || !(_waiting || _writing))
            {
                return;
            }

            long remaining = (_fired ? _ackDeadline : _deadline) - Stopwatch.GetTimestamp();
            if (remaining > 0)
            {
                _timer!.Change(ToSpan(remaining), Timeout.InfiniteTimeSpan);
                return;
            }

            abort = _fired;
        }

        if (abort)
        {
            _connection.Abort();
        }
        else
        {
            Fire(byToken: false);
        }
    }

    private void Fire(bool byToken)
    {
        lock (_gate)
        {
            if (!_active || _fired || !(_waiting || _writing))
            {
                return;
            }

            _fired = true;
            _byToken = byToken;
            TimeSpan bound = _connection.Options.CancellationTimeout;
            _ackDeadline =
                bound > TimeSpan.Zero && bound != Timeout.InfiniteTimeSpan
                    ? Stopwatch.GetTimestamp() + ToStopwatch(bound)
                    : long.MaxValue;
            if (_ackDeadline != long.MaxValue)
            {
                Timer().Change(bound, Timeout.InfiniteTimeSpan);
            }
            else
            {
                _timer?.Change(Timeout.Infinite, Timeout.Infinite);
            }

            // During a write the request's writer sends ATTENTION once the packet in flight is out. The send is
            // published under the gate: the acknowledgement can be read, and the next request start, before the
            // send's own completion runs, and that request must not miss it.
            _sent = _waiting;
            if (_waiting)
            {
                _send = Task.Run(_connection.SendAttentionAsync);
            }
        }
    }

    // The send Fire started, or null once a request has seen it finished: the stream takes one write at a time.
    public Task? PendingSend()
    {
        lock (_gate)
        {
            Task? send = _send;
            if (send is { IsCompleted: true })
            {
                _send = null;
            }

            return send;
        }
    }

    private Timer Timer() =>
        _timer ??= new Timer(static state => ((Attention)state!).OnTimer(), this, Timeout.Infinite, Timeout.Infinite);

    private static long ToStopwatch(TimeSpan span) => (long)(span.TotalSeconds * Stopwatch.Frequency);

    private static TimeSpan ToSpan(long stopwatchTicks) => TimeSpan.FromSeconds((double)stopwatchTicks / Stopwatch.Frequency);
}
