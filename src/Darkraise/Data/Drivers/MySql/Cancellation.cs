using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Security.Authentication;

namespace Darkraise.Data.Drivers.MySql;

// Sends KILL QUERY for a connection's running statement (spec §3.4).
[Experimental("DRDATA001")]
internal static class Cancellation
{
    // Opens an unpooled connection to the first connection's remote address (no new DNS answer) with the same options,
    // TLS and validation, sends KILL QUERY with the handshake's connection id and closes it, all within bound. Returns
    // null once the kill was sent and answered, else why it was not: no way to the server, a refusal or the bound.
    internal static async Task<Exception?> SendAsync(MySqlConnection connection, TimeSpan bound)
    {
        if (connection.RemoteEndPoint is not IPEndPoint endPoint)
        {
            return new DatabaseConnectionException(
                "The connection has no remote address to send a KILL QUERY to.",
                isTransient: false,
                outcomeUnknown: false
            );
        }

        using var timeout = new CancellationTokenSource();
        if (bound != Timeout.InfiniteTimeSpan)
        {
            timeout.CancelAfter(bound);
        }

        try
        {
            MySqlConnection kill = await MySqlConnection
                .OpenAsync(connection.Options, (_, _) => Task.FromResult(new[] { endPoint.Address }), timeout.Token)
                .ConfigureAwait(false);
            await using (kill.ConfigureAwait(false))
            {
                kill.MarkKillConnection();
                await kill.QueryTextAsync(
                        string.Create(CultureInfo.InvariantCulture, $"KILL QUERY {connection.ConnectionId}"),
                        timeout.Token
                    )
                    .ConfigureAwait(false);
            }

            return null;
        }
        catch (Exception e) when (e is IOException or AuthenticationException or DatabaseException or OperationCanceledException)
        {
            DriverLog.KillFailed(connection.Options, e);
            return e;
        }
    }
}

// The timeout and token of the command running on a connection. Each wait for the server arms them and ending the wait
// disarms them, so a caller's pause between reads never counts and nothing fires for a command that is not waiting.
// When one fires, KILL QUERY goes out on its own connection. A 1317 answering the command is the kill's answer and leaves
// the connection usable; once the kill is sent, every later wait of the command is bounded by Cancellation Timeout,
// past which the socket is closed; a command that completes before the kill lands has its connection closed behind it,
// so the kill reaches that command or a closed connection, never a later command.
[Experimental("DRDATA001")]
internal sealed class CommandCancellation(MySqlConnection connection) : IDisposable
{
    private readonly Lock _gate = new();
    private Timer? _timer;
    private TimeSpan _timeout = Timeout.InfiniteTimeSpan;
    private long _deadline;
    private long _killDeadline;

    // A drain's one deadline over all its waits (0: each wait gets the whole timeout).
    private long _drainDeadline;
    private int _command;
    private bool _active;
    private bool _waiting;
    private bool _fired;
    private bool _answered;
    private bool _byToken;

    // Why a fired command's connection was closed: its kill failed, or the wait after the kill passed its bound. With
    // neither, the server or the network closed it.
    private Exception? _killFailure;
    private bool _boundPassed;
    private CancellationToken _token;
    private CancellationTokenRegistration _registration;

    // A command has begun on the connection; the session setup before the first one reads unarmed.
    public bool Active => _active;

    // Starts a command; timeout is Timeout.InfiniteTimeSpan for none.
    public void Begin(TimeSpan timeout)
    {
        lock (_gate)
        {
            _active = true;
            _command++;
            _timeout = timeout;
            _fired = false;
            _answered = false;
            _killFailure = null;
            _boundPassed = false;
            _killDeadline = 0;
            _drainDeadline = 0;
        }
    }

    // The idle rule's drain at return (spec §3.5): every wait shares one deadline, bound from now, past which KILL QUERY
    // goes out; Timeout.InfiniteTimeSpan sets none. Each wait after the kill is bounded by Cancellation Timeout.
    public void BeginDrain(TimeSpan bound)
    {
        lock (_gate)
        {
            _active = true;
            _command++;
            _timeout = bound;
            _fired = false;
            _answered = false;
            _killFailure = null;
            _boundPassed = false;
            _killDeadline = 0;
            _drainDeadline =
                bound == Timeout.InfiniteTimeSpan
                    ? 0
                    : Stopwatch.GetTimestamp() + (long)(bound.TotalSeconds * Stopwatch.Frequency);
        }
    }

    // Sends KILL QUERY now, outside a wait: a drain past its byte bound, or past its deadline between buffered reads.
    public void Kill()
    {
        int command;
        lock (_gate)
        {
            if (!_active || _fired)
            {
                return;
            }

            _fired = true;
            _byToken = false;
            _timer?.Change(Timeout.Infinite, Timeout.Infinite);
            command = _command;
        }

        _ = Task.Run(() => KillAsync(command));
    }

    // The command's caller no longer waits on it: a drain reads under its own bound, which breaks the connection rather
    // than send a kill. A kill already out keeps its outcomes.
    public void End()
    {
        lock (_gate)
        {
            _active = false;
        }
    }

    public void Arm(CancellationToken cancellationToken)
    {
        bool abort = false;
        lock (_gate)
        {
            _waiting = true;
            _token = cancellationToken;
            if (_fired)
            {
                // The kill is out: its own bound limits the wait, once the kill was sent (long.MaxValue: no bound).
                if (_killDeadline is not 0 and not long.MaxValue)
                {
                    long remaining = _killDeadline - Stopwatch.GetTimestamp();
                    abort = remaining <= 0;
                    _boundPassed = abort;
                    if (!abort)
                    {
                        Timer().Change(Ticks(remaining), Timeout.InfiniteTimeSpan);
                    }
                }
            }
            else if (_drainDeadline != 0)
            {
                _deadline = _drainDeadline;
                Timer().Change(Ticks(Math.Max(0, _deadline - Stopwatch.GetTimestamp())), Timeout.InfiniteTimeSpan);
            }
            else if (_timeout != Timeout.InfiniteTimeSpan)
            {
                _deadline = Stopwatch.GetTimestamp() + (long)(_timeout.TotalSeconds * Stopwatch.Frequency);
                Timer().Change(_timeout, Timeout.InfiniteTimeSpan);
            }
        }

        if (abort)
        {
            connection.Abort();
            return;
        }

        if (cancellationToken.CanBeCanceled)
        {
            _registration = cancellationToken.UnsafeRegister(
                static state => ((CommandCancellation)state!).Fire(byToken: true),
                this
            );
        }
    }

    // Disposing the registration waits for a token callback already running, so after this nothing fires for the wait.
    public void Disarm()
    {
        _registration.Dispose();
        _registration = default;
        lock (_gate)
        {
            _waiting = false;
            _timer?.Change(Timeout.Infinite, Timeout.Infinite);
        }
    }

    // A caller statement's answer. 1317 after the kill is the kill's own answer; any other answer while the kill is out
    // completed despite it, and the connection is closed behind it, since the kill may still land.
    public void Observed(int? errorNumber)
    {
        bool close;
        lock (_gate)
        {
            if (!_fired || _answered)
            {
                return;
            }

            _answered = errorNumber == ErrorCodes.QueryInterrupted;
            close = !_answered;
        }

        if (close)
        {
            connection.Break();
        }
    }

    // The exception a caller sees for a server error: the kill's 1317 becomes the timeout or the cancellation.
    public Exception Answered(DatabaseServerException error)
    {
        lock (_gate)
        {
            if (!_fired || error.ErrorNumber != ErrorCodes.QueryInterrupted)
            {
                return error;
            }

            _answered = true;
            return _byToken
                ? new OperationCanceledException("The command was cancelled; the server stopped it.", error, _token)
                : new DatabaseTimeoutException(
                    "The command did not finish within its timeout; the server stopped it.",
                    isTransient: false,
                    outcomeUnknown: error.OutcomeUnknown,
                    error
                );
        }
    }

    // A read failed after the kill fired: the connection broke because the command did not end in time.
    public Exception? Failed(Exception failure)
    {
        lock (_gate)
        {
            if (!_fired)
            {
                return null;
            }

            if (_byToken)
            {
                var broken = new DatabaseConnectionException(
                    _killFailure is not null ? "The command's KILL QUERY failed; the connection is closed."
                        : _boundPassed
                            ? "The server did not end the command within the Cancellation Timeout after KILL QUERY; the connection is closed."
                        : "The connection was lost before the server ended the cancelled command.",
                    isTransient: false,
                    outcomeUnknown: true,
                    _killFailure ?? failure
                );
                return new OperationCanceledException("The command was cancelled; the connection is closed.", broken, _token);
            }

            return new DatabaseTimeoutException(
                _killFailure is not null
                        ? "The command did not finish within its timeout, and its KILL QUERY failed; the connection is closed."
                    : _boundPassed
                        ? "The command did not finish within its timeout, nor within the Cancellation Timeout after KILL QUERY; the connection is closed."
                    : "The command did not finish within its timeout, and the connection was lost before the server ended it.",
                isTransient: false,
                outcomeUnknown: true,
                _killFailure ?? failure
            );
        }
    }

    public void Dispose()
    {
        _timer?.Dispose();
    }

    // A timer may call back a little early, or late for a wait that already ended: only a wait past its deadline acts,
    // and an early call sets the timer again for the rest.
    private void OnTimer()
    {
        bool abort;
        lock (_gate)
        {
            if (!_waiting)
            {
                return;
            }

            if (_fired)
            {
                if (_killDeadline == 0)
                {
                    return;
                }

                long remaining = _killDeadline - Stopwatch.GetTimestamp();
                if (remaining > 0)
                {
                    _timer!.Change(Ticks(remaining), Timeout.InfiniteTimeSpan);
                    return;
                }

                abort = true;
                _boundPassed = true;
            }
            else
            {
                if (_timeout == Timeout.InfiniteTimeSpan)
                {
                    return;
                }

                long remaining = _deadline - Stopwatch.GetTimestamp();
                if (remaining > 0)
                {
                    _timer!.Change(Ticks(remaining), Timeout.InfiniteTimeSpan);
                    return;
                }

                abort = false;
            }
        }

        if (abort)
        {
            connection.Abort();
        }
        else
        {
            Fire(byToken: false);
        }
    }

    private void Fire(bool byToken)
    {
        int command;
        lock (_gate)
        {
            if (!_waiting || _fired || (byToken && !_token.IsCancellationRequested))
            {
                return;
            }

            _fired = true;
            _byToken = byToken;
            _timer?.Change(Timeout.Infinite, Timeout.Infinite);
            command = _command;
        }

        _ = Task.Run(() => KillAsync(command));
    }

    // Sends the kill, then bounds the command's waits by Cancellation Timeout. A kill that cannot be sent leaves the
    // command running with nothing to stop it, so the connection is closed, unless the command already ended.
    private async Task KillAsync(int command)
    {
        MySqlSourceOptions options = connection.Options;
        TimeSpan bound = Bound(options.CancellationTimeout);
        Exception? failure;
        try
        {
            if (options.BeforeKillForTest is { } hook)
            {
                await hook().ConfigureAwait(false);
            }

            if (connection.IsBroken || connection.IsClosed)
            {
                return;
            }

            failure = await Cancellation.SendAsync(connection, bound).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            // A fault outside SendAsync's expected failures (the test seam included) counts as a kill not sent.
            DriverLog.KillFailed(options, e);
            failure = e;
        }

        bool abort = false;
        lock (_gate)
        {
            if (command != _command)
            {
                return;
            }

            // The 1317 usually arrives before the kill connection closes; a batch's later answers still need the bound.
            if (failure is not null)
            {
                _killFailure = failure;
                abort = !_answered;
            }
            else if (bound != Timeout.InfiniteTimeSpan)
            {
                _killDeadline = Stopwatch.GetTimestamp() + (long)(bound.TotalSeconds * Stopwatch.Frequency);
                if (_waiting)
                {
                    Timer().Change(bound, Timeout.InfiniteTimeSpan);
                }
            }
            else
            {
                _killDeadline = long.MaxValue;
            }
        }

        if (abort)
        {
            connection.Abort();
        }
    }

    private Timer Timer() =>
        _timer ??= new Timer(static state => ((CommandCancellation)state!).OnTimer(), this, Timeout.Infinite, Timeout.Infinite);

    private static TimeSpan Ticks(long stopwatchTicks) => TimeSpan.FromSeconds((double)stopwatchTicks / Stopwatch.Frequency);

    private static TimeSpan Bound(TimeSpan cancellationTimeout) =>
        cancellationTimeout == TimeSpan.Zero ? Timeout.InfiniteTimeSpan : cancellationTimeout;
}
