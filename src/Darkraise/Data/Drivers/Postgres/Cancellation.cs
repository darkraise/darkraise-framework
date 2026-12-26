using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using Darkraise.Data.Drivers.Postgres.Protocol;

namespace Darkraise.Data.Drivers.Postgres;

// Sends a CancelRequest for a connection's running command.
[Experimental("DRDATA001")]
internal static class Cancellation
{
    // Connects to the connection's remote address (no new DNS answer), negotiates TLS exactly when the connection uses
    // it, with the same validation, sends the backend key and reads the socket to its end. Returns whether the server
    // closed the cancel socket within bound; a failure to reach it returns false.
    internal static async Task<bool> SendAsync(PostgresConnection connection, TimeSpan bound)
    {
        if (connection.RemoteEndPoint is not IPEndPoint endPoint || connection.SecretKey is not byte[] key)
        {
            return false;
        }

        using var timeout = new CancellationTokenSource(bound);
        try
        {
            using var socket = new Socket(endPoint.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            await socket.ConnectAsync(endPoint, timeout.Token).ConfigureAwait(false);
            var network = new NetworkStream(socket, ownsSocket: false);
            Stream stream = network;
            if (connection.UsesTls)
            {
                (stream, bool overTls) = await TlsNegotiation
                    .NegotiateAsync(network, connection.Options, timeout.Token)
                    .ConfigureAwait(false);
                if (!overTls)
                {
                    await stream.DisposeAsync().ConfigureAwait(false);
                    return false;
                }
            }

            await using (stream.ConfigureAwait(false))
            {
                using var writer = new MessageWriter();
                writer.WriteCancelRequest(connection.ProcessId, key);
                await stream.WriteAsync(writer.Written, timeout.Token).ConfigureAwait(false);
                await stream.FlushAsync(timeout.Token).ConfigureAwait(false);
                byte[] sink = new byte[64];
                while (await stream.ReadAsync(sink, timeout.Token).ConfigureAwait(false) > 0) { }
            }

            return true;
        }
        catch (Exception e)
            when (e
                    is IOException
                        or SocketException
                        or AuthenticationException
                        or DatabaseException
                        or OperationCanceledException
            )
        {
            DriverLog.CancelFailed(connection.Options, e);
            return false;
        }
    }
}

// The timeout and token of the command running on a connection. Each wait for the server arms them, and so does a read
// through ReadArmedAsync even when its message is already buffered; ending the wait or the read disarms them, so a
// caller's pause between reads never counts and nothing fires for a command that is not waiting or reading.
// When one fires, a CancelRequest is sent on its own socket; a command that has not ended within Cancellation Timeout of
// that breaks its connection, which ends the wait.
[Experimental("DRDATA001")]
internal sealed class CommandCancellation(PostgresConnection connection) : IDisposable
{
    private readonly Lock _gate = new();
    private Timer? _timer;
    private TimeSpan _timeout = Timeout.InfiniteTimeSpan;
    private long _deadline;
    private bool _waiting;
    private bool _fired;
    private bool _answered;
    private bool _byToken;
    private CancellationToken _token;
    private CancellationTokenRegistration _registration;
    private Task<bool>? _send;
    private TaskCompletionSource? _ended;

    // Starts a command; timeout is Timeout.InfiniteTimeSpan for none.
    public void Begin(TimeSpan timeout)
    {
        lock (_gate)
        {
            _timeout = timeout;
            _fired = false;
            _answered = false;
            _send = null;
            _ended = null;
        }
    }

    public void Arm(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_fired)
            {
                // The cancel is sent: its own bound limits the wait.
                return;
            }

            _waiting = true;
            _token = cancellationToken;
            if (_timeout != Timeout.InfiniteTimeSpan)
            {
                _deadline = Stopwatch.GetTimestamp() + (long)(_timeout.TotalSeconds * Stopwatch.Frequency);
                _timer ??= new Timer(
                    static state => ((CommandCancellation)state!).OnTimer(),
                    this,
                    Timeout.Infinite,
                    Timeout.Infinite
                );
                _timer.Change(_timeout, Timeout.InfiniteTimeSpan);
            }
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

    // A server error ended the command: 57014 after a fired cancel is the cancel's answer, and the connection stays
    // usable once the cancel socket is read to its end; returns the exception the caller sees.
    public async ValueTask<Exception> AnsweredAsync(DatabaseServerException error)
    {
        Task<bool>? send;
        bool byToken;
        lock (_gate)
        {
            if (!_fired || error.SqlState != ErrorCodes.QueryCanceled)
            {
                return error;
            }

            _answered = true;
            send = _send;
            byToken = _byToken;
        }

        if (send is not null && !await SentAsync(send).ConfigureAwait(false))
        {
            connection.Break();
        }

        return byToken
            ? new OperationCanceledException("The command was cancelled; the server stopped it.", error, _token)
            : new DatabaseTimeoutException(
                "The command did not finish within its timeout; the server stopped it.",
                isTransient: false,
                outcomeUnknown: error.OutcomeUnknown,
                error
            );
    }

    // ReadyForQuery ended the command. One that completed despite a fired cancel closes its connection, since the cancel
    // may still arrive and hit the next command.
    public void End()
    {
        bool close;
        lock (_gate)
        {
            close = _fired && !_answered;
            _ended?.TrySetResult();
            _fired = false;
        }

        if (close)
        {
            connection.Break();
        }
    }

    // A read failed after a cancel fired: the connection broke because the command did not end in time.
    public Exception? Failed(Exception failure)
    {
        lock (_gate)
        {
            if (!_fired)
            {
                return null;
            }

            _ended?.TrySetResult();
            var broken = new DatabaseConnectionException(
                "The server did not end the command within the Cancellation Timeout after the cancel request; the connection is closed.",
                isTransient: false,
                outcomeUnknown: true,
                failure
            );
            return _byToken
                ? new OperationCanceledException("The command was cancelled; the connection is closed.", broken, _token)
                : new DatabaseTimeoutException(
                    "The command did not finish within its timeout, nor within the Cancellation Timeout after the cancel request; the connection is closed.",
                    isTransient: false,
                    outcomeUnknown: true,
                    failure
                );
        }
    }

    public void Dispose()
    {
        _timer?.Dispose();
    }

    // A timer may call back a little early, or late for a wait that already ended: only a wait past its deadline fires,
    // and an early call sets the timer again for the rest. A late call that lands in a wait with no timeout is the
    // previous wait's, whose deadline it would otherwise compare.
    internal void OnTimer()
    {
        lock (_gate)
        {
            if (!_waiting || _fired || _timeout == Timeout.InfiniteTimeSpan)
            {
                return;
            }

            long remaining = _deadline - Stopwatch.GetTimestamp();
            if (remaining > 0)
            {
                _timer!.Change(TimeSpan.FromSeconds((double)remaining / Stopwatch.Frequency), Timeout.InfiniteTimeSpan);
                return;
            }
        }

        Fire(byToken: false);
    }

    private void Fire(bool byToken)
    {
        lock (_gate)
        {
            if (!_waiting || _fired || (byToken && !_token.IsCancellationRequested))
            {
                return;
            }

            _fired = true;
            _byToken = byToken;
            _ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Task ended = _ended.Task;
            _send = Task.Run(() => SendAsync(ended));
            _ = WatchAsync(_send, ended);
        }
    }

    private async Task<bool> SendAsync(Task ended)
    {
        PostgresSourceOptions options = connection.Options;
        if (options.BeforeCancelSend is { } hook)
        {
            await hook(CancellationToken.None).ConfigureAwait(false);
        }

        if (ended.IsCompleted || connection.IsBroken)
        {
            return true;
        }

        return await Cancellation.SendAsync(connection, Bound(options.CancellationTimeout)).ConfigureAwait(false);
    }

    private async Task WatchAsync(Task<bool> send, Task ended)
    {
        await SentAsync(send).ConfigureAwait(false);
        TimeSpan bound = Bound(connection.Options.CancellationTimeout);
        if (bound == Timeout.InfiniteTimeSpan)
        {
            return;
        }

        await ended.WaitAsync(bound).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (!ended.IsCompleted)
        {
            connection.Break();
        }
    }

    // A send that faulted outside Cancellation.SendAsync's expected failures (or in the test seam) counts as failed, so
    // the watch still bounds the command and the caller still sees the cancel's outcome.
    private static async Task<bool> SentAsync(Task<bool> send)
    {
        await ((Task)send).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _ = send.Exception;
        return send.IsCompletedSuccessfully && send.Result;
    }

    private static TimeSpan Bound(TimeSpan cancellationTimeout) =>
        cancellationTimeout == TimeSpan.Zero ? Timeout.InfiniteTimeSpan : cancellationTimeout;
}
