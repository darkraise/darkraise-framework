using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Darkraise.Data.Drivers.Postgres.Authentication;
using Darkraise.Data.Drivers.Postgres.Protocol;

namespace Darkraise.Data.Drivers.Postgres;

// One open connection to a PostgreSQL server. Every failure before the first ReadyForQuery is a
// DatabaseConnectionException (a NegotiateProtocolVersion or a malformed message a DatabaseProtocolException); a
// socket-level failure to reach the server, DNS included, and the connect Timeout are transient.
[Experimental("DRDATA001")]
internal sealed class PostgresConnection : DatabaseConnection
{
    // Bounds what a server can make the connection keep by naming ever new parameters.
    internal const int MaxServerParameters = 1024;

    // Bounds the bytes of names and values the retained server parameters hold.
    internal const int MaxServerParameterBytes = 256 * 1024;

    // The state reset a pooled connection's next command carries after a return (spec §3.4); it keeps prepared
    // statements, which DISCARD ALL would drop.
    internal const string ResetSql =
        "SET SESSION AUTHORIZATION DEFAULT; RESET ALL; CLOSE ALL; UNLISTEN *; SELECT pg_advisory_unlock_all(); DISCARD SEQUENCES; DISCARD TEMP";

    // A script's log line carries no parameters.
    private static readonly PostgresParameterWriter NoParameters = new(new DatabaseLimits());

    private readonly PostgresSourceOptions _options;
    private readonly Stream _stream;
    private readonly MessageReader _reader;
    private readonly MessageWriter _writer;
    private readonly WritePump _pump;
    private readonly PreparedStatements _statements;
    private readonly CommandCancellation _cancellation;
    private readonly List<StatementPlan> _plans = [];
    private uint[] _types = new uint[16];
    private long _pipeline;
    private readonly Dictionary<string, string> _serverParameters = new(StringComparer.Ordinal);
    private int _serverParameterBytes;
    private int _disposed;
    private PostgresRowReader? _activeReader;
    private volatile bool _broken;
    private PostgresTransaction? _transaction;

    // Null over a test stream; polled while the connection sits idle in the pool.
    private Socket? _socket;

    // Counts the returns to the pool: a command or batch created before the last return no longer runs.
    private int _lease;

    // Whether a pipeline or query ran since the last state reset was sent, and whether the next pipeline sends one.
    private bool _ranSinceReset;
    private bool _resetPending;

    // The BEGIN the next pipeline sends after its Closes, as an unnamed statement of its extended-protocol segment, so a
    // failed BEGIN makes the server skip the statements up to the Sync; set until the transaction's first command is sent.
    private string? _begin;

    private PostgresConnection(Stream stream, PostgresSourceOptions options, bool usesTls)
    {
        _options = options;
        _stream = stream;
        UsesTls = usesTls;
        _reader = new MessageReader(_stream, options.Limits);
        _writer = new MessageWriter();
        _pump = new WritePump(_stream, _reader, options, Break);
        _statements = new PreparedStatements(options.MaxAutoPrepare, options.AutoPrepareMinUsages);
        _cancellation = new CommandCancellation(this);
    }

    internal PostgresSourceOptions Options => _options;

    internal PreparedStatements Statements => _statements;

    // How each statement of the pipeline in flight was sent, in order.
    internal List<StatementPlan> Plans => _plans;

    internal override bool IsBroken => _broken;

    internal bool IsClosed => Volatile.Read(ref _disposed) != 0;

    internal int Lease => _lease;

    // Idle as the pool hands connections out: no reader open, no transaction open or pending, not broken (the idle rule).
    internal bool IsIdle =>
        !_broken && !IsClosed && _activeReader is null && _transaction is null && TransactionStatus == (byte)'I';

    internal CommandCancellation Cancellation => _cancellation;

    // The address the socket connected to; a cancel request goes there, not to a new DNS answer. Null over a test stream.
    internal EndPoint? RemoteEndPoint { get; private set; }

    // The transaction BeginTransactionAsync opened and nothing has ended yet. Whether the server holds it open is
    // TransactionStatus: T open, E failed, I none (its BEGIN failed, or a statement ended it).
    internal PostgresTransaction? Transaction => _transaction;

    // Whether the protocol runs over TLS; a cancel request goes over TLS exactly when its connection does.
    internal bool UsesTls { get; }

    internal int ProcessId { get; private set; }

    // Null when the server sent no BackendKeyData: such a connection cannot be cancelled.
    internal byte[]? SecretKey { get; private set; }

    internal byte TransactionStatus { get; private set; }

    internal IReadOnlyDictionary<string, string> ServerParameters => _serverParameters;

    // Test seam: when set, the next BeginTransactionAsync records this text in place of its isolation level's BEGIN, and
    // clears it even when it throws.
    internal string? BeginTextForTests { get; set; }

    // Test seam: the ReadyForQuery count the last send handed to the write pump.
    internal int LastExpectedReadyForTests { get; private set; }

    // A connection over a stream already in the post-startup state (as after ReadyForQuery); tests script the server.
    internal static PostgresConnection ForStream(Stream stream, PostgresSourceOptions options) =>
        new(stream, options, usesTls: false) { TransactionStatus = (byte)'I' };

    internal static async ValueTask<PostgresConnection> OpenAsync(
        PostgresSourceOptions options,
        Func<string, CancellationToken, Task<IPAddress[]>> resolver,
        CancellationToken cancellationToken
    )
    {
        try
        {
            PostgresConnection connection = await OpenCoreAsync(options, resolver, cancellationToken).ConfigureAwait(false);
            DriverLog.Opened(options, connection.UsesTls);
            return connection;
        }
        catch (DatabaseException e)
        {
            DriverLog.OpenFailed(options, e);
            throw;
        }
    }

    private static async ValueTask<PostgresConnection> OpenCoreAsync(
        PostgresSourceOptions options,
        Func<string, CancellationToken, Task<IPAddress[]>> resolver,
        CancellationToken cancellationToken
    )
    {
        string host = options.Host!;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (options.Timeout > TimeSpan.Zero)
        {
            timeout.CancelAfter(options.Timeout);
        }

        try
        {
            Socket socket = await ConnectAsync(host, options.Port, options.SocketBufferSize, resolver, timeout.Token)
                .ConfigureAwait(false);
            var network = new NetworkStream(socket, ownsSocket: true);
            Stream stream;
            bool usesTls;
            try
            {
                (stream, usesTls) = await TlsNegotiation.NegotiateAsync(network, options, timeout.Token).ConfigureAwait(false);
            }
            catch
            {
                await network.DisposeAsync().ConfigureAwait(false);
                throw;
            }

            var connection = new PostgresConnection(stream, options, usesTls)
            {
                RemoteEndPoint = socket.RemoteEndPoint,
                _socket = socket,
            };
            try
            {
                await connection.StartAsync(timeout.Token).ConfigureAwait(false);
                return connection;
            }
            catch
            {
                connection.Close();
                throw;
            }
        }
        catch (OperationCanceledException e) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new DatabaseConnectionException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Could not open a connection to {host}:{options.Port} within the Timeout of {options.Timeout.TotalSeconds:0.###} s."
                ),
                isTransient: true,
                outcomeUnknown: false,
                e
            );
        }
        catch (DatabaseConnectionException e) when (e.OutcomeUnknown)
        {
            // The reader assumes a command was sent; before ReadyForQuery none was.
            throw new DatabaseConnectionException(e.Message, isTransient: false, outcomeUnknown: false, e);
        }
    }

    public override DatabaseCommand CreateCommand(string sql)
    {
        ArgumentNullException.ThrowIfNull(sql);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        return new PostgresCommand(this, sql);
    }

    public override DatabaseBatch CreateBatch()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        return new PostgresBatch(this);
    }

    // No round trip: the BEGIN leads the transaction's first command in the same write.
    public override ValueTask<DatabaseTransaction> BeginTransactionAsync(
        IsolationLevel isolationLevel,
        CancellationToken cancellationToken = default
    )
    {
        // Consumed by this call whether or not it throws, so a refused begin cannot pass the text to a later one.
        string? beginText = BeginTextForTests;
        BeginTextForTests = null;
        string begin = isolationLevel switch
        {
            IsolationLevel.Unspecified => "BEGIN",
            IsolationLevel.ReadUncommitted => "BEGIN ISOLATION LEVEL READ UNCOMMITTED",
            IsolationLevel.ReadCommitted => "BEGIN ISOLATION LEVEL READ COMMITTED",
            IsolationLevel.RepeatableRead => "BEGIN ISOLATION LEVEL REPEATABLE READ",
            IsolationLevel.Serializable => "BEGIN ISOLATION LEVEL SERIALIZABLE",
            IsolationLevel.Snapshot or IsolationLevel.Chaos => throw new NotSupportedException(
                $"PostgreSQL has no isolation level {isolationLevel}; use RepeatableRead or Serializable."
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(isolationLevel), "The value is not an IsolationLevel."),
        };
        cancellationToken.ThrowIfCancellationRequested();
        CheckReady();
        if (_transaction is not null || TransactionStatus != (byte)'I')
        {
            throw new InvalidOperationException(
                "A transaction is already open on this connection; commit or roll it back before beginning another."
            );
        }

        _begin = beginText ?? begin;
        _transaction = new PostgresTransaction(this);
        return new ValueTask<DatabaseTransaction>(_transaction);
    }

    // Commits or rolls back the connection's transaction. One whose BEGIN was never sent ends without a round trip,
    // and one the server no longer holds (TransactionStatus I) cannot commit. The server answers the COMMIT of a failed
    // transaction with the tag ROLLBACK and no error.
    internal async ValueTask EndTransactionAsync(
        PostgresTransaction transaction,
        bool commit,
        CancellationToken cancellationToken
    )
    {
        if (!ReferenceEquals(_transaction, transaction))
        {
            throw new InvalidOperationException("The transaction was already committed or rolled back.");
        }

        CheckReady();
        _transaction = null;
        if (_begin is not null)
        {
            _begin = null;
            return;
        }

        if (TransactionStatus == (byte)'I')
        {
            if (commit)
            {
                throw new DatabaseException(
                    "The transaction is not open on the server: its BEGIN failed or a statement ended it, so nothing was committed."
                );
            }

            return;
        }

        string tag = await SimpleQueryAsync(commit ? "COMMIT" : "ROLLBACK", cancellationToken).ConfigureAwait(false);
        if (commit && tag == "ROLLBACK")
        {
            throw new DatabaseException(
                "The transaction was rolled back because a statement in it failed; nothing was committed."
            );
        }
    }

    // The connection broke or closed, which ended the transaction on the server.
    internal void ForgetTransaction()
    {
        _transaction = null;
        _begin = null;
    }

    // A command or batch runs only on the rent it was created in.
    internal void CheckLease(int lease)
    {
        if (lease != _lease)
        {
            throw new ObjectDisposedException(
                nameof(DatabaseConnection),
                "The connection this command was created on went back to the pool; create the command on an open connection."
            );
        }
    }

    // The idle rule on a return to the pool (spec §3.4): an open reader is drained within MaxDrainBytes and Cancellation
    // Timeout, else cancelled, else the connection breaks; an open transaction is then rolled back. The next command
    // carries the state reset when this rent ran anything. Returns whether the connection is idle; a failure breaks it.
    internal async ValueTask<bool> ReturnToIdleAsync()
    {
        _lease++;
        try
        {
            if (_activeReader is { } reader)
            {
                await DisposeReaderAsync(reader).ConfigureAwait(false);
            }

            if (!_broken && TransactionStatus is (byte)'T' or (byte)'E')
            {
                await SimpleQueryAsync("ROLLBACK", CancellationToken.None).ConfigureAwait(false);
            }

            ForgetTransaction();
        }
        catch (Exception e) when (e is DatabaseException or OperationCanceledException)
        {
            // The rollback failed or timed out: the session's state is unknown, so the pool must not hand it out.
            DriverLog.ReturnFailed(_options, e);
            Break();
        }

        if (_ranSinceReset && !_options.NoResetOnClose)
        {
            _resetPending = true;
        }

        _ranSinceReset = false;
        return IsIdle;
    }

    // A reader read to its end rethrows the error that ended its statements when it is disposed; disposed with its
    // connection, that error is logged instead and the connection, ready again, is kept.
    private async ValueTask DisposeReaderAsync(PostgresRowReader reader)
    {
        try
        {
            await reader.DisposeAsync().ConfigureAwait(false);
        }
        catch (DatabaseServerException e) when (!_broken)
        {
            DriverLog.StatementsRolledBack(_options, e);
        }
    }

    // Why the pool must not hand the connection out: it broke, or its socket is readable while idle (the server closed
    // it, reset it, or sent a message such as the FATAL of a shutdown).
    internal bool Unusable([NotNullWhen(true)] out string? reason)
    {
        reason =
            _broken ? "the connection broke"
            : IsClosed ? "the connection was closed"
            : null;
        if (reason is not null || _socket is not { } socket)
        {
            return reason is not null;
        }

        try
        {
            if (socket.Poll(0, SelectMode.SelectRead))
            {
                reason = socket.Available == 0 ? "closed by the server" : "the server sent a message while it was idle";
            }
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException)
        {
            reason = "its socket failed";
        }

        return reason is not null;
    }

    public override async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        // A reader read to its end only waits for ReadyForQuery, so it is read before Terminate to surface (as a log line) an
        // error at the end of its statements; any other reader is abandoned to Terminate, and so is that one when a zero
        // Cancellation Timeout leaves its wait unbounded.
        if (!_broken && _options.CancellationTimeout > TimeSpan.Zero && _activeReader is { EveryResultRead: true } reader)
        {
            try
            {
                await DisposeReaderAsync(reader).ConfigureAwait(false);
            }
            catch (DatabaseServerException e)
            {
                // The end of the statements broke the connection (a FATAL); closing is all that is left.
                DriverLog.StatementsRolledBack(_options, e);
            }
            catch (DatabaseException)
            {
                // The connection broke while the reader read on; closing is all that is left.
            }
        }

        DriverLog.Closed(_options);
        if (_broken)
        {
            Close();
            return;
        }

        try
        {
            _writer.Clear();
            _writer.WriteTerminate();
            await _stream.WriteAsync(_writer.Written).ConfigureAwait(false);
            await _stream.FlushAsync().ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException)
        {
            // The server is gone already; closing is all that is left.
        }
        finally
        {
            Close();
        }
    }

    // The running command went out outside a transaction and may commit a part by itself.
    internal bool CommitsUnseen { get; private set; }

    internal async ValueTask<PostgresRowReader> ExecuteAsync(
        string sql,
        PostgresParameterWriter parameters,
        TimeSpan? timeout,
        bool mayCommitUnseen,
        CancellationToken cancellationToken
    )
    {
        CheckReady();
        CheckTransactionOpen();
        TimeSpan bound = CommandTimeout(timeout);
        DriverLog.Executing(_options, sql, parameters);
        return await RunAsync(sql, parameters, statements: null, bound, mayCommitUnseen, cancellationToken).ConfigureAwait(false);
    }

    // Parse, Bind, Describe and Execute per statement and one Sync, in one pipeline: PostgreSQL runs the statements in
    // one implicit transaction outside an explicit one, and skips the rest after an error.
    internal async ValueTask<PostgresRowReader> ExecuteBatchAsync(
        IReadOnlyList<(string Sql, PostgresParameterWriter Parameters)> statements,
        TimeSpan? timeout,
        CancellationToken cancellationToken
    )
    {
        CheckReady();
        CheckTransactionOpen();
        if (statements.Count == 0)
        {
            throw new InvalidOperationException("The batch holds no statement; add one with Add first.");
        }

        TimeSpan bound = CommandTimeout(timeout);
        for (int i = 0; i < statements.Count; i++)
        {
            DriverLog.Executing(_options, statements[i].Sql, statements[i].Parameters);
        }

        return await RunAsync(null, null, statements, bound, mayCommitUnseen: false, cancellationToken).ConfigureAwait(false);
    }

    // A pending state reset and a pending BEGIN each go first as a Query of their own, read to ReadyForQuery before the
    // script is sent, so a failed one leaves the script unsent: a failed reset breaks the connection (the session's
    // state is unknown), a failed BEGIN leaves the transaction refusing commands as a failed pipelined BEGIN does. A
    // cancellation that leaves the connection unbroken sent nothing (any failure of a send breaks it), so the step stays
    // pending for the next command. So does a cancel or timeout the server answered: running the step again is safe,
    // since every statement of the reset can run twice and an answered BEGIN left no transaction open.
    internal override async ValueTask<long> ExecuteScriptAsync(
        string sql,
        bool mayCommitUnseen,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(sql);
        CheckReady();
        CheckTransactionOpen();
        TimeSpan timeout = CommandTimeout(null);
        DriverLog.Executing(_options, sql, NoParameters);
        if (_resetPending)
        {
            _resetPending = false;
            try
            {
                await RunScriptAsync(ResetSql, timeout, mayCommitUnseen: false, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception e) when (e is OperationCanceledException or DatabaseTimeoutException && !_broken)
            {
                _resetPending = true;
                throw;
            }
            catch (DatabaseServerException e)
            {
                Break();
                throw new DatabaseConnectionException(
                    "The state reset sent ahead of the script failed, so the connection is closed; the script was not sent.",
                    isTransient: false,
                    outcomeUnknown: false,
                    e
                );
            }

            CheckStepKept("state reset", cancellationToken);
        }

        if (_begin is { } begin)
        {
            _begin = null;
            try
            {
                await RunScriptAsync(begin, timeout, mayCommitUnseen: false, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception e)
                when (e is OperationCanceledException or DatabaseTimeoutException && !_broken && TransactionStatus == (byte)'I')
            {
                _begin = begin;
                throw;
            }

            CheckStepKept("BEGIN", cancellationToken);
        }

        return await RunScriptAsync(sql, timeout, mayCommitUnseen, cancellationToken).ConfigureAwait(false);
    }

    // A step that completed although its timeout or cancellation had fired closed the connection, since the cancel
    // request may still land: the script behind it cannot be sent.
    private void CheckStepKept(string step, CancellationToken cancellationToken)
    {
        if (!_broken)
        {
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();
        throw new DatabaseTimeoutException(
            $"The {step} sent ahead of the script did not finish within the command timeout, so the connection is closed; the script was not sent.",
            isTransient: true,
            outcomeUnknown: false
        );
    }

    // Ends a COPY FROM STDIN the server started: it ignores the pipeline's Sync while it waits for data, so CopyFail
    // goes with a Sync of its own.
    internal ValueTask RefuseCopyAsync(CancellationToken cancellationToken)
    {
        _writer.WriteCopyFail("COPY FROM STDIN is not supported through a command or batch.");
        _writer.WriteSync();
        return SendAsync(expectedReady: 1, Timeout.InfiniteTimeSpan, cancellationToken);
    }

    // The next message of a command's answer; ParameterStatus, NoticeResponse and NotificationResponse are taken in
    // between. Any failure but a server error leaves the protocol state unknown, so it breaks the connection. Only a
    // read that waits for the server arms the command's timeout and the caller's token.
    internal ValueTask<BackendMessage> ReadMessageAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                ValueTask<BackendMessage> next = _reader.ReadAsync(CancellationToken.None);
                if (!next.IsCompletedSuccessfully)
                {
                    return ReadSlowAsync(next, cancellationToken);
                }

                BackendMessage message = next.Result;
                if (!TakeAsynchronous(message))
                {
                    return new ValueTask<BackendMessage>(message);
                }
            }
        }
        catch
        {
            Break();
            throw;
        }
    }

    // Like ReadMessageAsync, but arms the command's timeout and token even when the message is already buffered, so a
    // token cancelled before the read sends the cancel. A drain past its bound reads this way: a client slower than the
    // server finds every message ready, never waits, and would otherwise never send it.
    internal ValueTask<BackendMessage> ReadArmedAsync(CancellationToken cancellationToken)
    {
        ValueTask<BackendMessage> next;
        try
        {
            next = _reader.ReadAsync(CancellationToken.None);
        }
        catch
        {
            Break();
            throw;
        }

        return ReadSlowAsync(next, cancellationToken);
    }

    internal void ReaderFinished(byte transactionStatus)
    {
        TransactionStatus = transactionStatus;
        AbandonPending();
        _reader.Reset();
        _cancellation.End();
    }

    internal void ReaderClosed(PostgresRowReader reader)
    {
        if (ReferenceEquals(_activeReader, reader))
        {
            _activeReader = null;
        }
    }

    // The protocol state is unknown: no command may run, and the socket is closed so the server ends the session.
    internal void Break()
    {
        _broken = true;
        _stream.Dispose();
    }

    private async ValueTask<BackendMessage> ReadSlowAsync(ValueTask<BackendMessage> next, CancellationToken cancellationToken)
    {
        try
        {
            BackendMessage message = await WaitAsync(next, cancellationToken).ConfigureAwait(false);
            while (TakeAsynchronous(message))
            {
                message = await NextAsync(cancellationToken).ConfigureAwait(false);
            }

            return message;
        }
        catch (Exception e)
        {
            Break();
            if (_cancellation.Failed(e) is { } cancelled)
            {
                throw cancelled;
            }

            throw;
        }
    }

    private ValueTask<BackendMessage> NextAsync(CancellationToken cancellationToken)
    {
        ValueTask<BackendMessage> next = _reader.ReadAsync(CancellationToken.None);
        return next.IsCompletedSuccessfully ? next : WaitAsync(next, cancellationToken);
    }

    private async ValueTask<BackendMessage> WaitAsync(ValueTask<BackendMessage> next, CancellationToken cancellationToken)
    {
        _cancellation.Arm(cancellationToken);
        try
        {
            return await next.ConfigureAwait(false);
        }
        finally
        {
            _cancellation.Disarm();
        }
    }

    // A malformed ErrorResponse or NoticeResponse leaves the protocol state unknown, so the connection breaks.
    internal ErrorFields ReadErrorFields(BackendMessage message)
    {
        try
        {
            return message.ReadErrorFields();
        }
        catch (DatabaseProtocolException)
        {
            Break();
            throw;
        }
    }

    private void Notice(BackendMessage message)
    {
        try
        {
            DriverLog.Notice(_options, message);
        }
        catch (DatabaseProtocolException)
        {
            Break();
            throw;
        }
    }

    private bool TakeAsynchronous(BackendMessage message)
    {
        switch (message.Type)
        {
            case (byte)'S':
                RecordParameter(message.ReadParameterStatus());
                return true;
            case (byte)'N':
                Notice(message);
                return true;
            case (byte)'A':
                return true;
            default:
                return false;
        }
    }

    // Null uses the source's Command Timeout; zero means none.
    private TimeSpan CommandTimeout(TimeSpan? timeout)
    {
        TimeSpan value = timeout ?? _options.CommandTimeout;
        ArgumentOutOfRangeException.ThrowIfLessThan(value, TimeSpan.Zero, nameof(DatabaseCommand.Timeout));
        return value == TimeSpan.Zero || value.TotalMilliseconds >= uint.MaxValue - 1 ? Timeout.InfiniteTimeSpan : value;
    }

    private void CheckReady()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (_activeReader is not null)
        {
            throw new InvalidOperationException("A reader is open on this connection; dispose it before the next command.");
        }

        if (_broken)
        {
            throw new DatabaseConnectionException(
                "The connection broke earlier and cannot run commands; open another.",
                isTransient: false,
                outcomeUnknown: false
            );
        }
    }

    // A transaction whose BEGIN was sent but which the server does not hold (its BEGIN failed or was cancelled, or a
    // statement ended it) refuses commands until it is rolled back: a command sent now would run in autocommit.
    private void CheckTransactionOpen()
    {
        if (_transaction is not null && _begin is null && TransactionStatus == (byte)'I')
        {
            throw new InvalidOperationException(
                "The transaction is not open on the server: its BEGIN failed or a statement ended it. Call RollbackAsync before running another command."
            );
        }
    }

    // Sends the command (sql and parameters) or the batch (statements) and reads up to its first result. A statement
    // the server no longer runs as prepared fails before anything reached the caller; outside an explicit transaction
    // the pipeline is then sent once more, unprepared, unless it may commit unseen: a procedure can raise that error too.
    private async ValueTask<PostgresRowReader> RunAsync(
        string? sql,
        PostgresParameterWriter? parameters,
        IReadOnlyList<(string Sql, PostgresParameterWriter Parameters)>? statements,
        TimeSpan timeout,
        bool mayCommitUnseen,
        CancellationToken cancellationToken
    )
    {
        CommitsUnseen = mayCommitUnseen && _transaction is null;
        for (bool prepare = true; ; prepare = false)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _cancellation.Begin(timeout);
            bool begin = _begin is not null;
            bool reset = _resetPending;
            int count = WritePipeline(sql, parameters, statements, prepare);
            _begin = null;
            _resetPending = false;
            _ranSinceReset = true;
            await SendAsync(1 + (reset ? 1 : 0), timeout, cancellationToken).ConfigureAwait(false);
            var reader = new PostgresRowReader(this, _reader, count, batch: statements is not null, begin, reset);
            _activeReader = reader;
            try
            {
                await reader.StartAsync(cancellationToken).ConfigureAwait(false);
                return reader;
            }
            catch (DatabaseServerException) when (prepare && reader.StaleStatement && !_broken && !CommitsUnseen)
            {
                _activeReader = null;
            }
            catch
            {
                // The caller never sees this reader, so it cannot dispose it.
                _activeReader = null;
                throw;
            }
        }
    }

    // Plans every statement first, so the Closes the plans need lead the pipeline; a pending state reset, a simple Query
    // with its own ReadyForQuery, goes before them, and a pending BEGIN after them, in the statements' segment.
    private int WritePipeline(
        string? sql,
        PostgresParameterWriter? parameters,
        IReadOnlyList<(string Sql, PostgresParameterWriter Parameters)>? statements,
        bool prepare
    )
    {
        int count = statements?.Count ?? 1;
        _plans.Clear();
        _pipeline++;
        try
        {
            for (int i = 0; i < count; i++)
            {
                (string text, PostgresParameterWriter values) = statements is null ? (sql!, parameters!) : statements[i];
                _plans.Add(prepare ? _statements.Plan(text, Types(values), _pipeline) : default);
            }

            if (_resetPending)
            {
                _writer.WriteQuery(ResetSql);
            }

            foreach (string name in _statements.Closes)
            {
                _writer.WriteClose((byte)'S', name);
            }

            if (_begin is not null)
            {
                _writer.WriteParse("", _begin, []);
                _writer.BeginBind("", "", [], 0);
                _writer.EndBind([]);
                _writer.WriteExecute("", 0);
            }

            for (int i = 0; i < count; i++)
            {
                (string text, PostgresParameterWriter values) = statements is null ? (sql!, parameters!) : statements[i];
                WriteStatement(text, values, _plans[i]);
            }

            _writer.WriteSync();
            _statements.ClosesWritten();
        }
        catch
        {
            _writer.Clear();
            AbandonPending();
            throw;
        }

        return count;
    }

    private ReadOnlySpan<uint> Types(PostgresParameterWriter parameters)
    {
        if (_types.Length < parameters.Count)
        {
            _types = new uint[parameters.Count];
        }

        Span<uint> types = _types.AsSpan(0, parameters.Count);
        parameters.WriteTypes(types);
        return types;
    }

    private void AbandonPending()
    {
        foreach (StatementPlan plan in _plans)
        {
            if (plan.Kind == StatementPlanKind.Prepare)
            {
                _statements.Abandon(plan.Statement!);
            }
        }
    }

    private void WriteStatement(string sql, PostgresParameterWriter parameters, StatementPlan plan)
    {
        int count = parameters.Count;
        string statement = plan.Statement?.Name ?? "";
        if (plan.Kind != StatementPlanKind.Prepared)
        {
            _writer.WriteParse(statement, sql, Types(parameters));
            if (plan.Kind == StatementPlanKind.Prepare)
            {
                _writer.WriteDescribe((byte)'S', statement);
            }
        }

        _writer.BeginBind("", statement, count == 0 ? [] : [1], count);
        parameters.WriteValues(_writer);
        _writer.EndBind([1]);
        if (plan.Kind == StatementPlanKind.Unnamed)
        {
            _writer.WriteDescribe((byte)'P', "");
        }

        _writer.WriteExecute("", 0);
    }

    // Runs a statement without parameters as a simple Query and returns its CommandComplete tag.
    private async ValueTask<string> SimpleQueryAsync(string sql, CancellationToken cancellationToken)
    {
        TimeSpan timeout = CommandTimeout(null);
        _cancellation.Begin(timeout);
        _ranSinceReset = true;
        _writer.WriteQuery(sql);
        await SendAsync(expectedReady: 1, timeout, cancellationToken).ConfigureAwait(false);
        string? tag = null;
        DatabaseServerException? failure = null;
        while (true)
        {
            BackendMessage message = await ReadMessageAsync(cancellationToken).ConfigureAwait(false);
            switch (message.Type)
            {
                case (byte)'C' when tag is null && failure is null:
                    tag = Parsed(message, static m => m.ReadCommandTag());
                    break;
                case (byte)'E' when tag is null && failure is null:
                    ErrorFields fields = ReadErrorFields(message);
                    failure = ServerErrors.ToException(fields, _options, statementIndex: null);
                    if (ServerErrors.IsFatal(fields))
                    {
                        Break();
                        throw failure;
                    }

                    break;
                case (byte)'Z':
                    TransactionStatus = Parsed(message, static m => m.TransactionStatus());
                    _reader.Reset();
                    Exception? thrown = failure is null ? null : await _cancellation.AnsweredAsync(failure).ConfigureAwait(false);
                    _cancellation.End();
                    if (thrown is not null)
                    {
                        throw thrown;
                    }

                    return tag ?? throw Unexpected(message);
                default:
                    throw Unexpected(message);
            }
        }
    }

    // One simple Query: any number of results, rows discarded, counts summed. After an error the server skips the rest
    // of the Query and sends ReadyForQuery. A COPY FROM STDIN is ended with CopyFail and no Sync: inside a simple Query
    // the server answers it with an error and the Query's own ReadyForQuery, and a Sync would add another. Once the token
    // is cancelled every read arms it, so the cancel is sent even to a server that streams faster than rows are discarded.
    private async ValueTask<long> RunScriptAsync(
        string sql,
        TimeSpan timeout,
        bool mayCommitUnseen,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        _cancellation.Begin(timeout);
        _ranSinceReset = true;
        _writer.WriteQuery(sql);
        await SendAsync(expectedReady: 1, timeout, cancellationToken).ConfigureAwait(false);
        long count = 0;
        DatabaseServerException? failure = null;
        while (true)
        {
            BackendMessage message = cancellationToken.IsCancellationRequested
                ? await ReadArmedAsync(cancellationToken).ConfigureAwait(false)
                : await ReadMessageAsync(cancellationToken).ConfigureAwait(false);
            switch (message.Type)
            {
                case (byte)'T' or (byte)'D' or (byte)'I' when failure is null:
                    break;
                case (byte)'C' when failure is null:
                    count = Parsed(message, count, static (m, sum) => Sum(sum, PostgresRowReader.RecordsFrom(m.Body)));
                    break;
                case (byte)'G' when failure is null:
                    _writer.WriteCopyFail("COPY FROM STDIN is not supported through a script.");
                    await SendAsync(expectedReady: 0, timeout, cancellationToken).ConfigureAwait(false);
                    break;
                case (byte)'H' or (byte)'W':
                    Break();
                    throw new DatabaseProtocolException(
                        $"The server sent {message.Name}: COPY TO STDOUT and replication do not run through a script, so the connection is closed."
                    );
                case (byte)'E' when failure is null:
                    ErrorFields fields = ReadErrorFields(message);
                    failure = ServerErrors.ToException(
                        fields,
                        _options,
                        statementIndex: null,
                        committedBefore: mayCommitUnseen && _transaction is null
                    );
                    if (ServerErrors.IsFatal(fields))
                    {
                        Break();
                        throw failure;
                    }

                    break;
                case (byte)'Z':
                    TransactionStatus = Parsed(message, static m => m.TransactionStatus());
                    _reader.Reset();
                    Exception? thrown = failure is null ? null : await _cancellation.AnsweredAsync(failure).ConfigureAwait(false);
                    _cancellation.End();
                    if (thrown is not null)
                    {
                        throw thrown;
                    }

                    return count;
                default:
                    throw Unexpected(message);
            }
        }
    }

    // A reply that fails to parse outside ReadMessageAsync leaves the rest of the answer unread, so it breaks the
    // connection.
    private T Parsed<T>(BackendMessage message, Func<BackendMessage, T> parse) => Parsed(message, parse, static (m, p) => p(m));

    private T Parsed<T, TState>(BackendMessage message, TState state, Func<BackendMessage, TState, T> parse)
    {
        try
        {
            return parse(message, state);
        }
        catch (DatabaseProtocolException)
        {
            Break();
            throw;
        }
    }

    private static long Sum(long count, long records) =>
        records <= long.MaxValue - count
            ? count + records
            : throw new DatabaseProtocolException("The server's affected counts for the script add up past Int64.MaxValue.");

    private DatabaseProtocolException Unexpected(BackendMessage message)
    {
        Break();
        return new DatabaseProtocolException($"The server sent {message.Name} where the driver did not expect it.");
    }

    // Sends what the writer holds, ending in one Sync or Query, through the pump; expectedReady is the number of
    // ReadyForQuery messages that answer it. A failed write sent no complete pipeline.
    private async ValueTask SendAsync(int expectedReady, TimeSpan timeout, CancellationToken cancellationToken)
    {
        LastExpectedReadyForTests = expectedReady;
        try
        {
            await _pump.SendAsync(_writer.Written, expectedReady, timeout, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException e)
        {
            Break();
            throw new DatabaseConnectionException(
                "The connection to the server broke while sending.",
                isTransient: true,
                outcomeUnknown: false,
                e
            );
        }
        catch
        {
            Break();
            throw;
        }
        finally
        {
            _writer.Reset();
        }
    }

    private static async Task<Socket> ConnectAsync(
        string host,
        int port,
        int? bufferSize,
        Func<string, CancellationToken, Task<IPAddress[]>> resolver,
        CancellationToken cancellationToken
    )
    {
        IPAddress[] addresses;
        try
        {
            addresses = await resolver(host, cancellationToken).ConfigureAwait(false);
        }
        catch (SocketException e)
        {
            throw new DatabaseConnectionException(
                $"Could not resolve the host {host}: {e.SocketErrorCode.ToString()}.",
                isTransient: true,
                outcomeUnknown: false,
                e
            );
        }

        SocketException? last = null;
        foreach (IPAddress address in addresses)
        {
            Socket? socket = null;
            try
            {
                socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                if (bufferSize is int size)
                {
                    socket.SendBufferSize = size;
                    socket.ReceiveBufferSize = size;
                }

                await socket.ConnectAsync(new IPEndPoint(address, port), cancellationToken).ConfigureAwait(false);
                return socket;
            }
            catch (SocketException e)
            {
                socket?.Dispose();
                last = e;
            }
            catch
            {
                socket?.Dispose();
                throw;
            }
        }

        string reason = last is null ? "the host resolves to no address" : last.SocketErrorCode.ToString();
        throw new DatabaseConnectionException(
            string.Create(CultureInfo.InvariantCulture, $"Could not connect to {host}:{port}: {reason}."),
            isTransient: true,
            outcomeUnknown: false,
            last
        );
    }

    private static List<KeyValuePair<string, string>> StartupParameters(PostgresSourceOptions options)
    {
        List<KeyValuePair<string, string>> parameters = [new("user", options.Username!)];
        if (!string.IsNullOrEmpty(options.Database))
        {
            parameters.Add(new("database", options.Database));
        }

        parameters.Add(new("client_encoding", "UTF8"));
        parameters.Add(new("DateStyle", "ISO, MDY"));
        if (!string.IsNullOrEmpty(options.ApplicationName))
        {
            parameters.Add(new("application_name", options.ApplicationName));
        }

        if (!string.IsNullOrEmpty(options.SearchPath))
        {
            parameters.Add(new("search_path", options.SearchPath));
        }

        return parameters;
    }

    private async Task StartAsync(CancellationToken cancellationToken)
    {
        _reader.InStartup = true;
        _writer.WriteStartupMessage(StartupParameters(_options));

        // No read-ahead: the authentication's reads observe the connect token, which a read the reader adopts does not.
        await SendAsync(expectedReady: 0, Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);

        await Authenticator
            .RunAsync(_reader, _writer, _stream, _options, overTls: UsesTls, cancellationToken)
            .ConfigureAwait(false);
        while (true)
        {
            BackendMessage message = await _reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            switch (message.Type)
            {
                case (byte)'S':
                    RecordParameter(message.ReadParameterStatus());
                    break;
                case (byte)'K':
                    ReadKey(message);
                    break;
                case (byte)'N':
                    Notice(message);
                    break;
                case (byte)'E':
                    throw ServerErrors.ConnectFailure(ReadErrorFields(message), _options);
                case (byte)'v':
                    throw Authenticator.NegotiationRefused(message);
                case (byte)'Z':
                    TransactionStatus = message.TransactionStatus();
                    _reader.Reset();
                    return;
                default:
                    throw new DatabaseProtocolException($"The server sent {message.Name} before ReadyForQuery.");
            }
        }
    }

    private void RecordParameter((string Name, string Value) parameter)
    {
        if (_serverParameters.Count >= MaxServerParameters && !_serverParameters.ContainsKey(parameter.Name))
        {
            throw new DatabaseProtocolException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The server reported more than {MaxServerParameters} distinct parameters in ParameterStatus."
                )
            );
        }

        // A repeated name replaces its value. The strings were decoded as strict UTF-8, so their UTF-8 byte counts are
        // the bytes received.
        long bytes = _serverParameters.TryGetValue(parameter.Name, out string? previous)
            ? _serverParameterBytes - Encoding.UTF8.GetByteCount(previous) + Encoding.UTF8.GetByteCount(parameter.Value)
            : _serverParameterBytes + Encoding.UTF8.GetByteCount(parameter.Name) + Encoding.UTF8.GetByteCount(parameter.Value);
        if (bytes > MaxServerParameterBytes)
        {
            throw new DatabaseProtocolException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The server reported more than {MaxServerParameterBytes} bytes of parameter names and values in ParameterStatus."
                )
            );
        }

        _serverParameters[parameter.Name] = parameter.Value;
        _serverParameterBytes = (int)bytes;
    }

    private void ReadKey(BackendMessage message)
    {
        ReadOnlySpan<byte> key = message.BackendSecretKey();
        if (key.Length != 4)
        {
            throw new DatabaseProtocolException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"BackendKeyData carries a {key.Length}-byte secret key; protocol 3.0 sends 4 bytes."
                )
            );
        }

        ProcessId = message.BackendProcessId();
        SecretKey = key.ToArray();
    }

    private void Close()
    {
        Volatile.Write(ref _disposed, 1);
        _cancellation.Dispose();
        _stream.Dispose();
        _reader.Dispose();
        _writer.Dispose();
    }
}
