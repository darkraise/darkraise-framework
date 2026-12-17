using System.Buffers.Binary;
using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Data.Drivers.MySql.Authentication;
using Darkraise.Data.Drivers.MySql.Protocol;
using Darkraise.Data.Drivers.MySql.Types;

namespace Darkraise.Data.Drivers.MySql;

// One MySQL session: the socket, the packet reader and writer, and what the handshake and the session setup reported
// (spec §3.2).
[Experimental("DRDATA001")]
internal sealed class MySqlConnection : DatabaseConnection
{
    private const byte ComQuit = 0x01;
    private const byte ComQuery = 0x03;
    private const byte ComStmtPrepare = 0x16;
    private const byte ComStmtClose = 0x19;
    private const byte ComSetOption = 0x1B;

    // COM_SET_OPTION's MYSQL_OPTION_MULTI_STATEMENTS_ON and _OFF.
    private const ushort MultiStatementsOn = 0;
    private const ushort MultiStatementsOff = 1;

    // ER_MAX_PREPARED_STMT_COUNT_REACHED, ER_UNSUPPORTED_PS.
    private const int PreparedStatementCap = 1461;
    private const int UnsupportedPreparedStatement = 1295;

    // The driver's own statements return one row; a server that sends more than this would only fill memory.
    private const int MaxKeptRows = 16;

    private readonly MySqlSourceOptions _options;
    private Stream _stream;
    private BoundedSend _send;
    private readonly PacketReader _reader;
    private readonly PacketWriter _writer = new();
    private readonly List<uint> _pendingCloses = [];
    private MySqlRowReader? _openReader;
    private int _disposed;
    private bool _broken;

    // The caller's statement was sent outside a transaction and may have committed a part by itself.
    private bool _commitsUnseen;
    private string? _brokenReason;
    private MySqlTransaction? _transaction;
    private readonly CommandCancellation _cancellation;
    private TimeSpan _commandTimeout;
    private bool _killConnection;
    private Socket? _socket;
    private int _lease;

    // The answers of the transaction prefix BeginWrite put ahead of the pending write.
    private int _prefixAnswers;

    // Spec §3.5's per-rent reset, and the answers of the reset BeginWrite put ahead of the pending write.
    private readonly SessionReset _reset;
    private int _resetAnswers;

    private MySqlConnection(Stream stream, MySqlSourceOptions options)
    {
        _options = options;
        _stream = stream;
        _reader = new PacketReader(stream, options.Limits);
        _send = new BoundedSend(stream, options.WriteObserver, Abandon);
        Statements = new PreparedStatements(options.MaxAutoPrepare);
        _cancellation = new CommandCancellation(this);
        _reset = new SessionReset(options);
        _commandTimeout = Bounded(options.DefaultCommandTimeout);
    }

    internal MySqlSourceOptions Options => _options;

    internal override bool IsBroken => _broken;

    internal bool IsClosed => Volatile.Read(ref _disposed) != 0;

    // Counts the returns to the pool; a command or batch runs only on the rent it was created in.
    internal int Lease => _lease;

    // Idle as the pool hands connections out: no reader open, no transaction open, the driver's or one the server
    // reports, not broken (the idle rule).
    internal bool IsIdle =>
        !_broken && !IsClosed && _openReader is null && _transaction is null && (StatusFlags & ServerStatus.InTransaction) == 0;

    internal PreparedStatements Statements { get; }

    // An explicit transaction the driver opened is in progress; the server's SERVER_STATUS_IN_TRANS is not this flag,
    // since the driver's own batch wrap sets that too.
    internal bool InTransaction => _transaction is not null;

    // The transaction BeginTransactionAsync opened and nothing has ended yet.
    internal MySqlTransaction? Transaction => _transaction;

    internal string ServerVersion { get; private set; } = "";

    internal bool UsesTls { get; private set; }

    internal uint ConnectionId { get; private set; }

    // The socket's remote address, where KILL QUERY goes; null over a test stream.
    internal IPEndPoint? RemoteEndPoint { get; private set; }

    // The flags the handshake response sent.
    internal uint ClientFlags { get; private set; }

    // The status flags of the last OK packet read.
    internal ushort StatusFlags { get; private set; }

    // The session-state entries of every OK packet read since the last write, for the reset probe.
    internal List<SessionStateEntry> LastSessionState { get; } = [];

    // The session setup's values: the first and third are global settings the server reported at setup.
    internal bool RollbackOnTimeout { get; private set; }

    internal long MaxAllowedPacket { get; private set; }

    internal bool ActivateAllRolesOnLogin { get; private set; }

    // The pool driver of a pooled connection, which counts its resets.
    internal MySqlPoolDriver? PoolDriver { get; set; }

    // The Kind a DATETIME column reads as: Unspecified for every rent, Utc while the ORM's MySQL provider holds the
    // connection (owner decision 6: its DATETIME columns hold UTC). A TIMESTAMP keeps Unspecified.
    internal DateTimeKind DateTimeReadKind { get; set; }

    // Whether a DECIMAL with more significant digits than decimal holds reads rounded, as C#'s decimal arithmetic
    // rounds: false for every rent, true while the ORM's MySQL provider holds the connection, whose computed divisions
    // and averages are cast to DECIMAL(65,28) and can carry 30 or more digits. A scale past 28 still refuses.
    internal bool RoundsDecimals { get; set; }

    // The physical connection behind what OpenConnectionAsync returned: the connection itself, or a pooled rent's.
    internal static MySqlConnection? Of(DatabaseConnection connection) =>
        connection switch
        {
            MySqlConnection direct => direct,
            MySqlLease lease => lease.Connection,
            _ => connection.Inner is { } inner ? Of(inner) : null,
        };

    // The wrap of the batch whose answers are being read, which watches every OK packet for an implicit commit.
    internal BatchWrap? Wrap { get; set; }

    // The payload bytes read so far, for the bound on a drain.
    internal long BytesRead => _reader.Consumed;

    // Each wait for the server is bounded by the running command's timeout.
    private TimeSpan CommandTimeout => _commandTimeout;

    // Starts a command under its timeout (DatabaseCommand.Timeout, else Default Command Timeout; zero means none).
    internal void BeginCommand(TimeSpan? timeout = null)
    {
        _commitsUnseen = false;
        _commandTimeout = Bounded(timeout ?? _options.DefaultCommandTimeout);
        if (!_killConnection)
        {
            _cancellation.Begin(_commandTimeout);
        }
    }

    // A KILL QUERY connection: its statement reads under the kill's own bound, which closes it rather than send a kill
    // of the kill.
    internal void MarkKillConnection() => _killConnection = true;

    // The caller has let go of the command (a reader's dispose): the rest is read under the drain's own bound.
    internal void EndCommandWaits() => _cancellation.End();

    // The idle rule's drain at return: its reads share one deadline, bound from now, past which KILL QUERY goes out.
    internal void BeginDrain(TimeSpan bound) => _cancellation.BeginDrain(bound);

    // Sends KILL QUERY for the running statement now (a drain past its bounds between waits).
    internal void KillRunningStatement() => _cancellation.Kill();

    // Zero means none, and so does a bound past what a timer accepts (uint.MaxValue - 1 milliseconds, about 49.7 days).
    private static TimeSpan Bounded(TimeSpan timeout)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(timeout, TimeSpan.Zero, nameof(DatabaseCommand.Timeout));
        return timeout == TimeSpan.Zero || timeout.TotalMilliseconds >= uint.MaxValue - 1 ? Timeout.InfiniteTimeSpan : timeout;
    }

    // A connection over a stream already past the session setup, for tests.
    internal static MySqlConnection ForStream(
        Stream stream,
        MySqlSourceOptions options,
        bool rollbackOnTimeout = false,
        bool activateAllRoles = false
    ) => new(stream, options) { RollbackOnTimeout = rollbackOnTimeout, ActivateAllRolesOnLogin = activateAllRoles };

    internal static async ValueTask<MySqlConnection> OpenAsync(
        MySqlSourceOptions options,
        Func<string, CancellationToken, Task<IPAddress[]>> resolver,
        CancellationToken cancellationToken
    )
    {
        try
        {
            MySqlConnection connection = await OpenCoreAsync(options, resolver, cancellationToken).ConfigureAwait(false);
            DriverLog.Opened(options, connection.UsesTls);
            return connection;
        }
        catch (DatabaseException e)
        {
            DriverLog.OpenFailed(options, e);
            throw;
        }
    }

    private static async ValueTask<MySqlConnection> OpenCoreAsync(
        MySqlSourceOptions options,
        Func<string, CancellationToken, Task<IPAddress[]>> resolver,
        CancellationToken cancellationToken
    )
    {
        string server = options.Server!;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (options.ConnectTimeout > TimeSpan.Zero)
        {
            timeout.CancelAfter(options.ConnectTimeout);
        }

        try
        {
            Socket socket = await ConnectAsync(server, options.Port, options.SocketBufferSize, resolver, timeout.Token)
                .ConfigureAwait(false);
            var connection = new MySqlConnection(new NetworkStream(socket, ownsSocket: true), options)
            {
                RemoteEndPoint = socket.RemoteEndPoint as IPEndPoint,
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
                    $"Could not open a connection to {server}:{options.Port} within the Connect Timeout of {options.ConnectTimeout.TotalSeconds:0.###} s."
                ),
                isTransient: true,
                outcomeUnknown: false,
                e
            );
        }
        catch (DatabaseConnectionException e) when (e.OutcomeUnknown)
        {
            // The reader assumes a command was sent; before the session setup completes none was.
            throw new DatabaseConnectionException(e.Message, isTransient: false, outcomeUnknown: false, e);
        }
        catch (DatabaseProtocolException e)
        {
            throw new DatabaseConnectionException(e.Message, isTransient: false, outcomeUnknown: false, e);
        }
    }

    public override DatabaseCommand CreateCommand(string sql)
    {
        ArgumentNullException.ThrowIfNull(sql);
        return new MySqlCommand(this, sql);
    }

    public override DatabaseBatch CreateBatch() => new MySqlBatch(this);

    // No round trip: the prefix leads the write of the transaction's first command (MySqlTransaction).
    public override ValueTask<DatabaseTransaction> BeginTransactionAsync(
        IsolationLevel isolationLevel,
        CancellationToken cancellationToken = default
    )
    {
        string? isolation = isolationLevel switch
        {
            IsolationLevel.Unspecified => null,
            IsolationLevel.ReadUncommitted => "SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED",
            IsolationLevel.ReadCommitted => "SET TRANSACTION ISOLATION LEVEL READ COMMITTED",
            IsolationLevel.RepeatableRead => "SET TRANSACTION ISOLATION LEVEL REPEATABLE READ",
            IsolationLevel.Serializable => "SET TRANSACTION ISOLATION LEVEL SERIALIZABLE",
            IsolationLevel.Snapshot or IsolationLevel.Chaos => throw new NotSupportedException(
                $"MySQL has no isolation level {isolationLevel}; use RepeatableRead or Serializable."
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(isolationLevel), "The value is not an IsolationLevel."),
        };
        cancellationToken.ThrowIfCancellationRequested();
        CheckReady();
        if (_transaction is not null)
        {
            throw new InvalidOperationException(
                "A transaction is already open on this connection; commit or roll it back before beginning another."
            );
        }

        _transaction = new MySqlTransaction(this, isolation, RollbackOnTimeout);
        return new ValueTask<DatabaseTransaction>(_transaction);
    }

    // The transaction ended: its closing write was made, or the session that held it is gone.
    internal void ForgetTransaction() => _transaction = null;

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

    // The idle rule on a return to the pool (spec §3.5): an open reader is drained within MaxDrainBytes and Cancellation
    // Timeout, past either its query is killed and the rest read within Cancellation Timeout more, else the connection
    // breaks; then a transaction still open, the driver's or one the server reports (a caller's BEGIN or XA START), is
    // rolled back and autocommit restored. A ROLLBACK the server refuses (an XA branch still active, 1399) breaks the
    // connection. Then a connection that ran a caller statement owes its next command the reset. Returns whether the
    // connection is idle; every failure is logged.
    internal async ValueTask<bool> ReturnToIdleAsync()
    {
        _lease++;
        await BringToIdleAsync().ConfigureAwait(false);
        OweReset();
        return IsIdle;
    }

    private async ValueTask BringToIdleAsync()
    {
        if (_openReader is { } reader)
        {
            try
            {
                await reader.DrainAtReturnAsync().ConfigureAwait(false);
            }
            catch (Exception e) when (e is DatabaseException or OperationCanceledException)
            {
                // A wrapped batch's failed COMMIT; the wrap's closing write still rolled back and restored autocommit.
                DriverLog.ReturnFailed(_options, "the unread batch's COMMIT failed", e);
            }
        }

        if (!_broken && !IsClosed && (_transaction is not null || (StatusFlags & ServerStatus.InTransaction) != 0))
        {
            MySqlTransaction? transaction = _transaction;
            ForgetTransaction();
            if (transaction is { PrefixPending: true } && (StatusFlags & ServerStatus.InTransaction) == 0)
            {
                // Nothing of the transaction reached the server.
                return;
            }

            try
            {
                BeginCommand();
                if (
                    await new BatchWrap(RollbackOnTimeout)
                        .CloseAsync(this, commit: false, CancellationToken.None)
                        .ConfigureAwait(false) is
                    { } refused
                )
                {
                    DriverLog.ReturnFailed(
                        _options,
                        $"its ROLLBACK or SET autocommit=1 was refused ({ServerErrors.Describe(refused)})",
                        exception: null
                    );
                }
            }
            catch (Exception e) when (e is DatabaseException or OperationCanceledException)
            {
                _broken = true;
                DriverLog.ReturnFailed(_options, "its ROLLBACK failed", e);
            }
        }
    }

    // Spec §3.5's per-rent reset: COM_RESET_CONNECTION frees every prepared statement, so the cache and the closes left
    // to send go now and the next command prepares again; a reset that cannot restore the session closes it instead.
    private void OweReset()
    {
        if (_broken || IsClosed)
        {
            return;
        }

        if (_reset.Owe(out string? closeReason))
        {
            _broken = true;
            _brokenReason = closeReason;
            DriverLog.ReturnFailed(_options, closeReason, exception: null);
        }
        else if (_reset.Pending)
        {
            Statements.Clear();
            _pendingCloses.Clear();
        }
    }

    // Why the pool must not hand the connection out: it broke, or it is readable while idle (the server closed it, or
    // sent the ERR of an idle timeout (4031) or a shutdown (1053)).
    internal bool Unusable([NotNullWhen(true)] out string? reason)
    {
        reason =
            _broken ? _brokenReason ?? "the connection broke"
            : IsClosed ? "the connection was closed"
            : _reader.HasBuffered ? "the server sent a message while it was idle"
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

    // A caller's script over COM_QUERY (spec §3.4): COM_SET_OPTION turns multi-statements on before it and off after it
    // in the same write, so no other command ever runs more than one statement. Outside an explicit transaction the
    // batch's wrap surrounds it, which makes its DML all-or-nothing and costs a second round trip for the closing write.
    // MySQL stops a script at its first error; its rows are read and dropped, and the affected counts summed.
    internal override async ValueTask<long> ExecuteScriptAsync(
        string sql,
        bool mayCommitUnseen,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(sql);
        CheckIdle();
        BeginCommand();
        byte[] text = TextCodecs.Encode(sql, "The script");
        CheckPacketSize(1 + text.Length, statementIndex: null);
        DriverLog.Executing(_options, sql, parameters: null);
        BatchWrap? wrap = InTransaction ? null : new BatchWrap(RollbackOnTimeout);
        Answer answer;
        try
        {
            BeginWrite();
            if (wrap is not null)
            {
                BatchWrap.WritePrefix(this);
            }

            WriteSetOption(MultiStatementsOn);
            _writer.BeginCommand();
            _writer.BeginPacket();
            _writer.WriteByte(ComQuery);
            _writer.WriteBytes(text);
            _writer.EndPacket();
            byte scriptAnswer = _writer.SequenceId;
            WriteSetOption(MultiStatementsOff);
            _commitsUnseen = mayCommitUnseen && !InTransaction;
            int answers = 3 + (wrap is null ? 0 : BatchWrap.PrefixAnswers);
            await SendWrittenAsync(answers, prepares: 0, several: true, cancellationToken).ConfigureAwait(false);
            if (wrap is not null)
            {
                await wrap.ReadPrefixAsync(this, cancellationToken).ConfigureAwait(false);
            }

            await ReadSetOptionAsync(cancellationToken).ConfigureAwait(false);
            answer = await ReadAnswerAsync(null, scriptAnswer, 0, cancellationToken).ConfigureAwait(false);
            if (answer.Error is { } fatal && ServerErrors.EndsSession(fatal.ErrorNumber))
            {
                // The server closed the session: nothing more answers, and nothing of the wrap was committed.
                Wrap = null;
                throw ServerError(fatal, statementIndex: null, wrap?.MayHaveCommitted == true);
            }

            await ReadSetOptionAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (e is DatabaseConnectionException or DatabaseProtocolException or OperationCanceledException)
        {
            _broken = true;
            Wrap = null;
            throw;
        }

        if (wrap is not null)
        {
            if (answer.Error is null)
            {
                await wrap.CommitAsync(this, disposing: false, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await wrap.CloseAsync(this, commit: false, cancellationToken).ConfigureAwait(false);
            }
        }

        return answer.Error is { } error
            ? throw ServerError(error, statementIndex: null, wrap?.MayHaveCommitted == true)
            : answer.AffectedRows;
    }

    // One driver statement over COM_QUERY, its rows' fields as text (null for NULL).
    internal async ValueTask<List<string?[]>> QueryTextAsync(string sql, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sql);
        var rows = new List<string?[]>();
        Answer answer = await QueryAsync(sql, rows, cancellationToken).ConfigureAwait(false);
        return answer.Error is { } error ? throw ServerError(error, statementIndex: null) : rows;
    }

    // Appends a COM_QUERY to the pending write; several make one write, each a command of its own.
    internal void WriteQuery(string sql)
    {
        _writer.BeginCommand();
        _writer.BeginPacket();
        _writer.WriteByte(ComQuery);
        _writer.WriteBytes(Encoding.UTF8.GetBytes(sql));
        _writer.EndPacket();
    }

    private void WriteSetOption(ushort option)
    {
        _writer.BeginCommand();
        _writer.BeginPacket();
        _writer.WriteByte(ComSetOption);
        _writer.WriteByte((byte)option);
        _writer.WriteByte((byte)(option >> 8));
        _writer.EndPacket();
    }

    // COM_SET_OPTION answers with an OK packet (header 0xFE under CLIENT_DEPRECATE_EOF) or an ERR. A refused toggle
    // leaves the session's multi-statement setting unknown, so the connection breaks; the script may have run.
    private async ValueTask ReadSetOptionAsync(CancellationToken cancellationToken)
    {
        _reader.SequenceId = 1;
        ReadOnlyMemory<byte> answer = await ReadPacketAsync(PacketKind.Ok, cancellationToken).ConfigureAwait(false);
        if (!answer.IsEmpty && answer.Span[0] == PacketHeaders.Err)
        {
            _broken = true;
            ErrPacket error = ErrPacket.Parse(answer.Span);
            throw new DatabaseConnectionException(
                $"The server refused COM_SET_OPTION around the script ({ServerErrors.Describe(error)}), so whether the script ran is unknown and the connection is closed.",
                isTransient: false,
                outcomeUnknown: true,
                ServerError(error, statementIndex: null)
            );
        }

        Observe(OkPacket.Parse(answer.Span), statementIndex: null);
    }

    // Runs one caller statement and returns the reader of its answer, whose first result header is read: prepared
    // once and cached (spec §3.4), executed with its parameters in binary; a statement the server refuses to prepare
    // runs through COM_QUERY. Outside an explicit transaction a statement the server lost (1243) or wants re-prepared
    // (1615) is prepared and run once more, since its answer began with the error and nothing reached the caller.
    // A statement that may commit unseen is never run again: a procedure can raise either error itself.
    // Under ForceTextProtocolForTest a statement without parameters goes through COM_QUERY instead.
    internal async ValueTask<MySqlRowReader> ExecuteAsync(
        string sql,
        MySqlParameterWriter parameters,
        TimeSpan? timeout,
        bool mayCommitUnseen,
        CancellationToken cancellationToken
    )
    {
        mayCommitUnseen &= !InTransaction;
        CheckIdle();
        BeginCommand(timeout);
        CheckPacketSize(1 + Encoding.UTF8.GetByteCount(sql), statementIndex: null);
        CheckPacketSize(parameters.ExecutePayloadLength(), statementIndex: null);
        DriverLog.Executing(_options, sql, parameters);
        if (_options.ForceTextProtocolForTest)
        {
            if (parameters.Count > 0)
            {
                throw new NotSupportedException("The text protocol carries no parameters; this statement has some.");
            }

            _commitsUnseen = mayCommitUnseen;
            return await QueryReaderAsync(sql, cancellationToken).ConfigureAwait(false);
        }

        for (bool rerun = false; ; rerun = true)
        {
            PreparedStatements.Entry statement = await PrepareAsync(sql, parameters.Count, cancellationToken)
                .ConfigureAwait(false);
            // A refused COM_STMT_PREPARE ran nothing, so its error keeps its own outcome.
            _commitsUnseen = mayCommitUnseen;
            if (statement.IsRefused)
            {
                return await QueryReaderAsync(sql, cancellationToken).ConfigureAwait(false);
            }

            if (statement.ParameterCount != parameters.Count)
            {
                if (!statement.IsCached)
                {
                    _pendingCloses.Add(statement.StatementId);
                }

                throw new ArgumentException(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"The statement has {statement.ParameterCount} parameter placeholders, but {parameters.Count} parameters were added."
                    )
                );
            }

            try
            {
                BeginWrite();
                _writer.BeginCommand();
                _writer.BeginPacket();
                parameters.WriteExecute(_writer, statement.StatementId);
                _writer.EndPacket();
                await SendWrittenAsync(1, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception e) when (e is DatabaseConnectionException or DatabaseProtocolException or OperationCanceledException)
            {
                _broken = true;
                throw;
            }

            if (!statement.IsCached)
            {
                _pendingCloses.Add(statement.StatementId);
            }

            try
            {
                return await StartReaderAsync(binary: true, statement, cancellationToken).ConfigureAwait(false);
            }
            catch (DatabaseServerException e)
                when (e.ErrorNumber is ErrorCodes.UnknownStatementHandler or ErrorCodes.NeedReprepare)
            {
                Statements.Remove(
                    statement,
                    close: e.ErrorNumber == ErrorCodes.NeedReprepare && statement.IsCached,
                    _pendingCloses
                );
                if (rerun || InTransaction || mayCommitUnseen)
                {
                    throw;
                }
            }
        }
    }

    // The next packet of the answer being read; a failure that leaves the protocol out of step breaks the connection.
    internal ValueTask<ReadOnlyMemory<byte>> ReadPacketAsync(PacketKind kind, CancellationToken cancellationToken)
    {
        try
        {
            if (_cancellation.Active)
            {
                return ReadAsync(kind, cancellationToken);
            }

            ValueTask<ReadOnlyMemory<byte>> read = _reader.ReadAsync(kind, cancellationToken);
            return read.IsCompletedSuccessfully ? read : WatchAsync(read);
        }
        catch (Exception e) when (Breaks(e))
        {
            _broken = true;
            throw;
        }
    }

    internal void Break() => _broken = true;

    // Breaks the connection, keeping why for the next command's message and the pool's log.
    internal void Break(string reason)
    {
        _broken = true;
        _brokenReason ??= reason;
    }

    // Closes the socket under a pending read, which then fails: the command did not end in time.
    internal void Abort() => Abandon();

    // A server error on a command that was written; an error that ends the session (1053, 4031), or a packet above
    // max_allowed_packet (1153), after which the server closes the connection, breaks it.
    // A 1317 answering the driver's KILL QUERY becomes the command's timeout or cancellation.
    internal Exception ServerError(ErrPacket error, int? statementIndex, bool committedBefore = false)
    {
        if (ServerErrors.EndsSession(error.ErrorNumber) || error.ErrorNumber == ErrorCodes.PacketTooLarge)
        {
            _broken = true;
        }

        return _cancellation.Answered(
            ServerErrors.ToException(error, _options, statementIndex, committedBefore || _commitsUnseen)
        );
    }

    // An OK packet: of the caller's statement at the given index, which the wrap and the transaction watch, or (null)
    // of a driver command, which the wrap does not: after an error that rolled the wrap's transaction back it lacks
    // SERVER_STATUS_IN_TRANS, which is no implicit commit. The transaction keeps its tracker value either way.
    internal void Observe(OkPacket ok, int? statementIndex)
    {
        if (statementIndex is int index)
        {
            _cancellation.Observed(errorNumber: null);
            Wrap?.Observe(ok, index);
            _transaction?.State.Answered(ok, index);
            _reset.Answered(ok, index);
        }
        else
        {
            _transaction?.State.Keep(ok);
        }

        StatusFlags = ok.StatusFlags;
        if (ok.SessionState.Count > 0)
        {
            LastSessionState.AddRange(ok.SessionState);
        }
    }

    // The ERR answering the caller's statement at the given index.
    internal void ObserveFailure(ErrPacket error, int statementIndex)
    {
        _reset.Failed(error, statementIndex);
        Wrap?.Failed(error.ErrorNumber, statementIndex);
        _cancellation.Observed(error.ErrorNumber);
        _transaction?.State.Failed(error.ErrorNumber, statementIndex);
    }

    // Test use only: caller-built packets in one write, and the OK answer of each but a COM_STMT_CLOSE, which has
    // none. Every answer is read before a server error is thrown, so the connection stays in step.
    internal async ValueTask<IReadOnlyList<OkPacket>> SendRawForTestAsync(
        ReadOnlyMemory<byte> packets,
        CancellationToken cancellationToken
    )
    {
        CheckIdle();
        int answers = 0;
        for (int position = 0; position + 4 < packets.Length; )
        {
            ReadOnlySpan<byte> header = packets.Span[position..];
            if (header[4] != ComStmtClose)
            {
                answers++;
            }

            position += 4 + (header[0] | (header[1] << 8) | (header[2] << 16));
        }

        await SendAsync(packets, cancellationToken).ConfigureAwait(false);
        var oks = new List<OkPacket>(answers);
        ErrPacket? error = null;
        for (int i = 0; i < answers; i++)
        {
            _reader.SequenceId = 1;
            ReadOnlyMemory<byte> answer = await _reader.ReadAsync(PacketKind.Ok, cancellationToken).ConfigureAwait(false);
            if (!answer.IsEmpty && answer.Span[0] == PacketHeaders.Err)
            {
                error ??= ErrPacket.Parse(answer.Span);
                continue;
            }

            OkPacket ok = OkPacket.Parse(answer.Span);
            Observe(ok, statementIndex: 0);
            oks.Add(ok);
        }

        return error is null ? oks : throw ServerError(error, statementIndex: null);
    }

    internal void ReaderClosed(MySqlRowReader reader)
    {
        if (ReferenceEquals(_openReader, reader))
        {
            _openReader = null;
        }
    }

    // Sends the pending write, whose commands answer with `answers` OK, ERR or result-set answers; the answer's first
    // packet carries the id after the write's last packet.
    internal ValueTask SendWrittenAsync(int answers, CancellationToken cancellationToken) =>
        SendWrittenAsync(answers, prepares: 0, several: false, cancellationToken);

    // Sends the pending write through the bounded send under the command timeout, reading ahead its answers (`results`
    // answers of commands, then `prepares` answers of COM_STMT_PREPARE) while a long write is flushed. A write that
    // breaks or stops before it is sent whole ran none of its commands, since the server runs a command only once its
    // last byte arrives, unless it holds several caller statements: one sent whole before the stop may have run and
    // committed implicitly, so the outcome is unknown.
    internal async ValueTask SendWrittenAsync(int results, int prepares, bool several, CancellationToken cancellationToken)
    {
        LastSessionState.Clear();
        int prefix = _prefixAnswers;
        _prefixAnswers = 0;
        int reset = _resetAnswers;
        _resetAnswers = 0;
        try
        {
            await _send
                .SendAsync(
                    _writer.Written,
                    new AnswerCount(_reader, results + reset + prefix, prepares),
                    CommandTimeout,
                    cancellationToken
                )
                .ConfigureAwait(false);
        }
        catch (IOException e)
        {
            _broken = true;
            throw new DatabaseConnectionException(
                "The connection to the server broke while writing.",
                isTransient: !several,
                outcomeUnknown: several,
                e
            );
        }
        catch (DatabaseTimeoutException e) when (several && !e.OutcomeUnknown)
        {
            _broken = true;
            throw new DatabaseTimeoutException(
                "The server did not take the batch within the command timeout; a statement sent whole before the stop may have run, so the connection is closed.",
                isTransient: false,
                outcomeUnknown: true,
                e
            );
        }
        catch (Exception e) when (e is DatabaseException or OperationCanceledException)
        {
            _broken = true;
            throw;
        }

        byte answer = _writer.SequenceId;
        _writer.Clear();
        if (reset > 0)
        {
            await ReadResetAsync(reset, cancellationToken).ConfigureAwait(false);
        }

        if (prefix > 0)
        {
            // The transaction's prefix leads the write, so its answers come first.
            await _transaction!.ReadPrefixAsync(cancellationToken).ConfigureAwait(false);
        }

        _reader.SequenceId = answer;
    }

    // Starts a write led by the reset owed since the last return, then by the statement closes still to send, then by
    // the transaction's prefix when no command of the transaction has been sent yet.
    internal void BeginWrite()
    {
        _writer.Clear();
        _resetAnswers = _reset.Pending ? _reset.Write(_writer, ActivateAllRolesOnLogin) : 0;
        WritePendingCloses();
        _prefixAnswers = 0;
        if (_transaction is { PrefixPending: true } transaction)
        {
            transaction.WritePrefix();
            _prefixAnswers = transaction.PrefixAnswers;
        }
    }

    // The sequence id the next answer starts with: the id after its command's last packet.
    internal void ExpectAnswer(byte sequenceId) => _reader.SequenceId = sequenceId;

    // A statement the server lost (1243) or wants re-prepared (1615) leaves the cache; the second is still on the
    // server, so it is closed.
    internal void DropStatement(PreparedStatements.Entry statement, int errorNumber) =>
        Statements.Remove(statement, close: errorNumber == ErrorCodes.NeedReprepare && statement.IsCached, _pendingCloses);

    // The batch's statements (spec §3.4 Batches): the cold ones prepared in one write, then every statement in one
    // execute write, led by the wrap's prefix when there are two or more outside an explicit transaction; returns the
    // reader of the answers with the first statement's first result header read. Sizes are checked before any I/O. The
    // closes of statements that left the cache during the batch, or never entered it, lead the write after the execute
    // write, since the batch still executes them.
    internal async ValueTask<MySqlRowReader> ExecuteBatchAsync(
        List<(string Sql, MySqlParameterWriter Parameters)> statements,
        CancellationToken cancellationToken
    )
    {
        CheckIdle();
        BeginCommand();
        if (statements.Count == 0)
        {
            throw new InvalidOperationException("The batch has no statements.");
        }

        byte[][] texts = new byte[statements.Count][];
        for (int i = 0; i < statements.Count; i++)
        {
            texts[i] = TextCodecs.Encode(statements[i].Sql, "The statement");
            CheckPacketSize(1 + texts[i].Length, i);
            CheckPacketSize(statements[i].Parameters.ExecutePayloadLength(), i);
        }

        foreach ((string sql, MySqlParameterWriter parameters) in statements)
        {
            DriverLog.Executing(_options, sql, parameters);
        }

        bool wrapped = statements.Count > 1 && !InTransaction;
        var answers = new MySqlRowReader.Statement[statements.Count];
        var closes = new List<uint>();
        try
        {
            PreparedStatements.Entry[] entries = await PrepareBatchAsync(statements, texts, closes, cancellationToken)
                .ConfigureAwait(false);
            for (int i = 0; i < statements.Count; i++)
            {
                if (!entries[i].IsRefused && entries[i].ParameterCount != statements[i].Parameters.Count)
                {
                    throw new ArgumentException(
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"Statement {i} of the batch has {entries[i].ParameterCount} parameter placeholders, but {statements[i].Parameters.Count} parameters were added."
                        )
                    );
                }
            }

            try
            {
                BeginWrite();
                if (wrapped)
                {
                    BatchWrap.WritePrefix(this);
                }

                for (int i = 0; i < statements.Count; i++)
                {
                    _writer.BeginCommand();
                    _writer.BeginPacket();
                    if (entries[i].IsRefused)
                    {
                        _writer.WriteByte(ComQuery);
                        _writer.WriteBytes(texts[i]);
                    }
                    else
                    {
                        statements[i].Parameters.WriteExecute(_writer, entries[i].StatementId);
                    }

                    _writer.EndPacket();
                    answers[i] = new MySqlRowReader.Statement(
                        Entry: entries[i].IsRefused ? null : entries[i],
                        AnswerSequence: _writer.SequenceId
                    );
                }

                int expected = statements.Count + (wrapped ? BatchWrap.PrefixAnswers : 0);
                await SendWrittenAsync(expected, prepares: 0, several: statements.Count > 1, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception e) when (e is DatabaseConnectionException or DatabaseProtocolException or OperationCanceledException)
            {
                _broken = true;
                throw;
            }
        }
        finally
        {
            _pendingCloses.AddRange(closes);
        }

        var reader = new MySqlRowReader(this, answers, wrapped ? new BatchWrap(RollbackOnTimeout) : null);
        _openReader = reader;
        try
        {
            await reader.StartAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            _openReader = null;
            Wrap = null;
            throw;
        }

        return reader;
    }

    // Reads one command's answer, every result of it: an OK, an ERR, or result sets whose rows are kept as text when
    // rows is not null.
    internal ValueTask<Answer> ReadAnswerAsync(List<string?[]>? rows, CancellationToken cancellationToken) =>
        ReadAnswerAsync(rows, 1, statementIndex: null, cancellationToken);

    internal ValueTask<Answer> ReadAnswerAsync(List<string?[]>? rows, byte sequenceId, CancellationToken cancellationToken) =>
        ReadAnswerAsync(rows, sequenceId, statementIndex: null, cancellationToken);

    // As above for an answer that starts at the given sequence id, to the caller's statement at statementIndex or (null)
    // to a driver command; rows not kept are skipped unparsed, so a binary answer can be drained too.
    internal async ValueTask<Answer> ReadAnswerAsync(
        List<string?[]>? rows,
        byte sequenceId,
        int? statementIndex,
        CancellationToken cancellationToken
    )
    {
        _reader.SequenceId = sequenceId;
        long affected = 0;
        try
        {
            while (true)
            {
                ReadOnlyMemory<byte> header = await ReadAsync(PacketKind.ResultSetHeader, cancellationToken)
                    .ConfigureAwait(false);
                OkPacket ok;
                switch (PacketReader.ReadResultSetHeader(header.Span, _options.Limits, out int columns))
                {
                    case ResultSetHeader.Error:
                        return Failed(ErrPacket.Parse(header.Span));
                    case ResultSetHeader.LocalInfile:
                        _broken = true;
                        throw new DatabaseProtocolException(
                            "The server asked for a LOCAL INFILE transfer, which this driver never performs."
                        );
                    case ResultSetHeader.Ok:
                        ok = OkPacket.Parse(header.Span);
                        affected += (long)Math.Min(ok.AffectedRows, long.MaxValue);
                        break;
                    default:
                        (OkPacket end, ErrPacket? failed) = await ReadRowsAsync(columns, rows, cancellationToken)
                            .ConfigureAwait(false);
                        if (failed is not null)
                        {
                            return Failed(failed);
                        }

                        ok = end;
                        break;
                }

                Observe(ok, statementIndex);
                if ((ok.StatusFlags & ServerStatus.MoreResultsExist) == 0)
                {
                    return new Answer(null, affected);
                }
            }
        }
        catch (Exception e) when (Breaks(e))
        {
            _broken = true;
            throw;
        }

        Answer Failed(ErrPacket error)
        {
            if (statementIndex is int index)
            {
                ObserveFailure(error, index);
            }

            return new Answer(error, affected);
        }
    }

    public override async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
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
            _writer.BeginCommand();
            _writer.BeginPacket();
            _writer.WriteByte(ComQuit);
            _writer.EndPacket();
            _options.WriteObserver?.Invoke(_writer.Written);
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

    private async ValueTask<Answer> QueryAsync(string sql, List<string?[]>? rows, CancellationToken cancellationToken)
    {
        CheckIdle();
        BeginCommand();
        DriverLog.Executing(_options, sql, parameters: null);
        try
        {
            BeginWrite();
            WriteQuery(sql);
            await SendWrittenAsync(1, cancellationToken).ConfigureAwait(false);
            return await ReadAnswerAsync(rows, 1, 0, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (e is DatabaseConnectionException or DatabaseProtocolException or OperationCanceledException)
        {
            _broken = true;
            throw;
        }
    }

    // Before a command: the connection is ready and its transaction, if any, is not lost.
    private void CheckIdle()
    {
        CheckReady();
        _transaction?.State.Check();
    }

    internal void CheckReady()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (_broken)
        {
            throw new DatabaseConnectionException(
                _brokenReason is null ? "The connection is broken." : $"The connection is broken: {_brokenReason}.",
                isTransient: false,
                outcomeUnknown: false
            );
        }

        if (_openReader is not null)
        {
            throw new InvalidOperationException(
                "A reader is open on this connection; dispose it before starting another command."
            );
        }
    }

    // The cached statement, or a new prepare: the server's statement cap (1461) evicts the cache's older half and
    // the prepare is tried once more outside an explicit transaction; a statement without parameters the server
    // refuses to prepare (1295) is remembered as refused. Any other refusal surfaces and leaves the connection idle.
    private async ValueTask<PreparedStatements.Entry> PrepareAsync(
        string sql,
        int parameterCount,
        CancellationToken cancellationToken
    )
    {
        if (Statements.TryGet(sql, out PreparedStatements.Entry? cached) && !(cached.IsRefused && parameterCount > 0))
        {
            return cached;
        }

        byte[] text = TextCodecs.Encode(sql, "The statement");
        for (bool retried = false; ; retried = true)
        {
            PrepareAnswer answer;
            try
            {
                BeginWrite();
                _writer.BeginCommand();
                _writer.BeginPacket();
                _writer.WriteByte(ComStmtPrepare);
                _writer.WriteBytes(text);
                _writer.EndPacket();
                await SendWrittenAsync(0, prepares: 1, several: false, cancellationToken).ConfigureAwait(false);

                _reader.SequenceId = 1;
                answer = await ReadPrepareAnswerAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception e) when (e is DatabaseConnectionException or DatabaseProtocolException or OperationCanceledException)
            {
                _broken = true;
                throw;
            }

            switch (answer.Error?.ErrorNumber)
            {
                case null:
                    return Statements.Add(sql, answer.StatementId, answer.ParameterCount, _pendingCloses);
                case UnsupportedPreparedStatement when parameterCount == 0:
                    return Statements.AddRefused(sql, _pendingCloses);
                case PreparedStatementCap when !retried && !InTransaction:
                    Statements.EvictOlderHalf(_pendingCloses);
                    continue;
                default:
                    throw ServerError(answer.Error!, statementIndex: null);
            }
        }
    }

    // The entry of each of the batch's statements (spec §3.4 Batches): the cached ones as they are, the cold ones
    // prepared in one write, one prepare per distinct text. A cold statement without parameters the server refuses
    // (1295) is remembered as refused and runs through COM_QUERY; the statement cap (1461) evicts the cache's older
    // half and those prepares are tried once more outside an explicit transaction, the evicted statements this batch
    // does not run closed by that retry's write; any other refusal fails the batch with the first refused statement's
    // index, before anything executes, and leaves the connection idle. A statement prepared but kept out of the cache,
    // or evicted while the batch still runs it, has its id added to closes.
    private async ValueTask<PreparedStatements.Entry[]> PrepareBatchAsync(
        List<(string Sql, MySqlParameterWriter Parameters)> statements,
        byte[][] texts,
        List<uint> closes,
        CancellationToken cancellationToken
    )
    {
        var slots = new List<BatchSlot>();
        var bySql = new Dictionary<string, int>(StringComparer.Ordinal);
        int[] slotOf = new int[statements.Count];
        for (int i = 0; i < statements.Count; i++)
        {
            (string sql, MySqlParameterWriter parameters) = statements[i];
            if (!bySql.TryGetValue(sql, out int slot))
            {
                slot = slots.Count;
                bySql.Add(sql, slot);
                Statements.TryGet(sql, out PreparedStatements.Entry? cached);
                slots.Add(new BatchSlot(i, cached));
            }

            slotOf[i] = slot;
            if (parameters.Count > 0)
            {
                slots[slot].HasParameters = true;
            }
        }

        var cold = new List<BatchSlot>();
        foreach (BatchSlot slot in slots)
        {
            // A statement refused while it had no parameters is prepared again when an occurrence carries some.
            if (slot.Entry is { IsRefused: true } && slot.HasParameters)
            {
                slot.Entry = null;
            }

            if (slot.Entry is null)
            {
                cold.Add(slot);
            }
        }

        for (bool retried = false; cold.Count > 0; retried = true)
        {
            PrepareAnswer[] answers = await PrepareColdAsync(cold, texts, cancellationToken).ConfigureAwait(false);
            var capped = new List<BatchSlot>();
            bool refused = false;
            for (int k = 0; k < cold.Count; k++)
            {
                BatchSlot slot = cold[k];
                PrepareAnswer answer = answers[k];
                string sql = statements[slot.First].Sql;
                switch (answer.Error?.ErrorNumber)
                {
                    case null:
                        slot.Entry = Statements.Add(sql, answer.StatementId, answer.ParameterCount, closes);
                        if (!slot.Entry.IsCached)
                        {
                            closes.Add(answer.StatementId);
                        }

                        break;
                    case UnsupportedPreparedStatement when !slot.HasParameters:
                        slot.Entry = Statements.AddRefused(sql, closes);
                        break;
                    case PreparedStatementCap when !retried && !InTransaction:
                        slot.Error = answer.Error;
                        capped.Add(slot);
                        break;
                    default:
                        slot.Error = answer.Error;
                        refused = true;
                        break;
                }
            }

            if (capped.Count == 0 || refused)
            {
                break;
            }

            Statements.EvictOlderHalf(closes);
            var used = new HashSet<uint>();
            foreach (BatchSlot slot in slots)
            {
                if (slot.Entry is { IsRefused: false } entry)
                {
                    used.Add(entry.StatementId);
                }
            }

            for (int c = closes.Count - 1; c >= 0; c--)
            {
                if (!used.Contains(closes[c]))
                {
                    _pendingCloses.Add(closes[c]);
                    closes.RemoveAt(c);
                }
            }

            cold = capped;
        }

        // Slots are in the order of their first statement, so the first without an entry is the failing one; a
        // statement still capped after the retry, or left capped beside another refusal, fails with its 1461.
        foreach (BatchSlot slot in slots)
        {
            if (slot.Entry is null)
            {
                throw ServerError(slot.Error!, slot.First);
            }
        }

        var entries = new PreparedStatements.Entry[statements.Count];
        for (int i = 0; i < statements.Count; i++)
        {
            entries[i] = slots[slotOf[i]].Entry!;
        }

        return entries;
    }

    // One write of a COM_STMT_PREPARE per cold statement, led by the closes still to send, and their answers in order.
    private async ValueTask<PrepareAnswer[]> PrepareColdAsync(
        List<BatchSlot> cold,
        byte[][] texts,
        CancellationToken cancellationToken
    )
    {
        var answers = new PrepareAnswer[cold.Count];
        try
        {
            BeginWrite();
            byte[] sequences = new byte[cold.Count];
            for (int k = 0; k < cold.Count; k++)
            {
                _writer.BeginCommand();
                _writer.BeginPacket();
                _writer.WriteByte(ComStmtPrepare);
                _writer.WriteBytes(texts[cold[k].First]);
                _writer.EndPacket();
                sequences[k] = _writer.SequenceId;
            }

            await SendWrittenAsync(0, cold.Count, several: false, cancellationToken).ConfigureAwait(false);

            for (int k = 0; k < cold.Count; k++)
            {
                _reader.SequenceId = sequences[k];
                answers[k] = await ReadPrepareAnswerAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (e is DatabaseConnectionException or DatabaseProtocolException or OperationCanceledException)
        {
            _broken = true;
            throw;
        }

        return answers;
    }

    // The bound on what the driver writes, checked before any I/O; the server's max_allowed_packet is read at setup.
    private void CheckPacketSize(long payload, int? statementIndex)
    {
        if (MaxAllowedPacket > 0 && payload > MaxAllowedPacket)
        {
            string statement = statementIndex is int index
                ? string.Create(CultureInfo.InvariantCulture, $"Statement {index} of the batch")
                : "The statement";
            throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{statement} makes a packet of {payload} bytes, above the server's max_allowed_packet of {MaxAllowedPacket} bytes."
                )
            );
        }
    }

    // A send given up part way: the server may hold part of the write, so the session cannot continue.
    private void Abandon()
    {
        _broken = true;
        _stream.Dispose();
    }

    // One statement over COM_QUERY, its rows read as text.
    private async ValueTask<MySqlRowReader> QueryReaderAsync(string sql, CancellationToken cancellationToken)
    {
        byte[] text = TextCodecs.Encode(sql, "The statement");
        try
        {
            BeginWrite();
            _writer.BeginCommand();
            _writer.BeginPacket();
            _writer.WriteByte(ComQuery);
            _writer.WriteBytes(text);
            _writer.EndPacket();
            await SendWrittenAsync(1, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (e is DatabaseConnectionException or DatabaseProtocolException or OperationCanceledException)
        {
            _broken = true;
            throw;
        }

        return await StartReaderAsync(binary: false, statement: null, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask<MySqlRowReader> StartReaderAsync(
        bool binary,
        PreparedStatements.Entry? statement,
        CancellationToken cancellationToken
    )
    {
        var reader = new MySqlRowReader(this, binary, statement);
        _openReader = reader;
        try
        {
            await reader.StartAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            _openReader = null;
            throw;
        }

        return reader;
    }

    // The reset's answers lead the write's. Once it is sent the session owes nothing; a refused part leaves the
    // session's state unknown while the command behind it may have run, so the connection breaks with the outcome
    // unknown. A reset is counted and logged once every part is answered.
    private async ValueTask ReadResetAsync(int answers, CancellationToken cancellationToken)
    {
        string? cause = _reset.Sent();
        for (int i = 0; i < answers; i++)
        {
            if ((await ReadAnswerAsync(null, cancellationToken).ConfigureAwait(false)).Error is { } refused)
            {
                _broken = true;
                throw new DatabaseConnectionException(
                    $"The server refused the session reset sent ahead of the command ({ServerErrors.Describe(refused)}); the command may have run, so the connection is closed.",
                    isTransient: false,
                    outcomeUnknown: true,
                    ServerError(refused, statementIndex: null)
                );
            }
        }

        DriverLog.Reset(_options, cause);
        PoolDriver?.CountReset();
    }

    // A COM_STMT_CLOSE per statement left to close; the server answers none.
    private void WritePendingCloses()
    {
        foreach (uint statement in _pendingCloses)
        {
            _writer.BeginCommand();
            _writer.BeginPacket();
            _writer.WriteByte(ComStmtClose);
            _writer.WriteUInt32(statement);
            _writer.EndPacket();
        }

        _pendingCloses.Clear();
    }

    // COM_STMT_PREPARE_OK (the status 0x00, the statement id, the column and parameter counts, a filler and the warning
    // count), then a definition per parameter and per column, which the execute's answer repeats; or the server's ERR,
    // which leaves the connection idle. Adding the statement to the cache is the caller's.
    private async ValueTask<PrepareAnswer> ReadPrepareAnswerAsync(CancellationToken cancellationToken)
    {
        ReadOnlyMemory<byte> first = await ReadAsync(PacketKind.PrepareOk, cancellationToken).ConfigureAwait(false);
        ReadOnlySpan<byte> answer = first.Span;
        if (!answer.IsEmpty && answer[0] == PacketHeaders.Err)
        {
            return new PrepareAnswer(ErrPacket.Parse(answer), 0, 0);
        }

        if (answer.Length < 12 || answer[0] != PacketHeaders.Ok)
        {
            throw PacketReader.Malformed(PacketKind.PrepareOk, "it is not a COM_STMT_PREPARE_OK");
        }

        uint statement = BinaryPrimitives.ReadUInt32LittleEndian(answer[1..]);
        int columns = BinaryPrimitives.ReadUInt16LittleEndian(answer[5..]);
        int parameters = BinaryPrimitives.ReadUInt16LittleEndian(answer[7..]);
        if (columns > _options.Limits.MaxColumns)
        {
            throw PacketReader.LimitExceeded(
                nameof(DatabaseLimits.MaxColumns),
                _options.Limits.MaxColumns,
                (ulong)columns,
                PacketKind.PrepareOk,
                "columns"
            );
        }

        for (int i = 0; i < parameters + columns; i++)
        {
            await ReadAsync(PacketKind.ColumnDefinition, cancellationToken).ConfigureAwait(false);
        }

        return new PrepareAnswer(null, statement, parameters);
    }

    private async ValueTask<ReadOnlyMemory<byte>> WatchAsync(ValueTask<ReadOnlyMemory<byte>> read)
    {
        try
        {
            return await read.ConfigureAwait(false);
        }
        catch (Exception e) when (Breaks(e))
        {
            _broken = true;
            throw;
        }
    }

    // A read of a command's answer: an answer not yet buffered is awaited with the command's timeout and the token armed,
    // which send KILL QUERY rather than drop the socket; before the first command the token reaches the read itself.
    private ValueTask<ReadOnlyMemory<byte>> ReadAsync(PacketKind kind, CancellationToken cancellationToken)
    {
        if (!_cancellation.Active)
        {
            return _reader.ReadAsync(kind, cancellationToken);
        }

        ValueTask<ReadOnlyMemory<byte>> read = _reader.ReadAsync(kind, CancellationToken.None);
        return read.IsCompletedSuccessfully ? read : ReadArmedAsync(read, cancellationToken);
    }

    private async ValueTask<ReadOnlyMemory<byte>> ReadArmedAsync(
        ValueTask<ReadOnlyMemory<byte>> read,
        CancellationToken cancellationToken
    )
    {
        try
        {
            _cancellation.Arm(cancellationToken);
            return await read.ConfigureAwait(false);
        }
        catch (Exception e) when (Breaks(e) || e is IOException or ObjectDisposedException)
        {
            _broken = true;
            if (_cancellation.Failed(e) is { } cancelled)
            {
                throw cancelled;
            }

            throw;
        }
        finally
        {
            _cancellation.Disarm();
        }
    }

    private static bool Breaks(Exception e) =>
        e is OperationCanceledException || (e is DatabaseException && e is not DatabaseServerException);

    // Under CLIENT_DEPRECATE_EOF: the column definitions, then the rows up to the OK packet ending them.
    private async ValueTask<(OkPacket Ok, ErrPacket? Error)> ReadRowsAsync(
        int columns,
        List<string?[]>? rows,
        CancellationToken cancellationToken
    )
    {
        for (int i = 0; i < columns; i++)
        {
            await ReadAsync(PacketKind.ColumnDefinition, cancellationToken).ConfigureAwait(false);
        }

        while (true)
        {
            ReadOnlyMemory<byte> row = await ReadAsync(PacketKind.Row, cancellationToken).ConfigureAwait(false);
            if (PacketReader.IsEndOfRows(row.Span))
            {
                return (OkPacket.Parse(row.Span), null);
            }

            if (!row.IsEmpty && row.Span[0] == PacketHeaders.Err)
            {
                return (default, ErrPacket.Parse(row.Span));
            }

            if (rows is null)
            {
                continue;
            }

            if (rows.Count == MaxKeptRows)
            {
                throw PacketReader.Malformed(
                    PacketKind.Row,
                    $"the answer to a statement of the driver has more than {MaxKeptRows} rows"
                );
            }

            string?[] values = new string?[columns];
            int position = 0;
            for (int i = 0; i < columns; i++)
            {
                if (
                    PacketReader.ReadField(row.Span, ref position, _options.Limits, PacketKind.Row, out int start, out int length)
                )
                {
                    values[i] = Encoding.UTF8.GetString(row.Span.Slice(start, length));
                }
            }

            if (position != row.Length)
            {
                throw PacketReader.Malformed(PacketKind.Row, "bytes follow its last field");
            }

            rows.Add(values);
        }
    }

    internal async Task StartAsync(CancellationToken cancellationToken)
    {
        ReadOnlyMemory<byte> first = await _reader.ReadAsync(PacketKind.Handshake, cancellationToken).ConfigureAwait(false);
        if (!first.IsEmpty && first.Span[0] == PacketHeaders.Err)
        {
            throw ServerErrors.ConnectFailure(ErrPacket.Parse(first.Span), _options);
        }

        Handshake handshake = Handshake.Parse(first.Span);
        handshake.Check();
        ServerVersion = handshake.ServerVersion;
        ConnectionId = handshake.ConnectionId;
        bool overTls = MySqlTls.Uses(_options, handshake.Capabilities);
        UsesTls = overTls;
        ClientFlags = Handshake.ClientFlags(_options) | (overTls ? CapabilityFlags.Ssl : 0);
        _writer.Clear();
        _writer.SequenceId = _reader.SequenceId;
        if (overTls)
        {
            Handshake.WriteSslRequest(_writer, ClientFlags);
            await SendAsync(_writer.Written, cancellationToken).ConfigureAwait(false);
            _writer.Clear();
            _stream = await MySqlTls.AuthenticateAsync(_stream, _options, cancellationToken).ConfigureAwait(false);
            _reader.UseStream(_stream);
            _send = new BoundedSend(_stream, _options.WriteObserver, Abandon);
        }

        var flow = new AuthenticationFlow(_options, isSecure: overTls, SendAsync);
        byte[] authData = flow.Begin(handshake.Plugin, handshake.PluginData);
        try
        {
            handshake.WriteResponse(_writer, _options, ClientFlags, authData);
            await SendAsync(_writer.Written, cancellationToken).ConfigureAwait(false);
            _reader.SequenceId = _writer.SequenceId;
        }
        finally
        {
            // The scramble can be attacked offline, and the buffer goes back to a shared pool.
            _writer.Erase();
            CryptographicOperations.ZeroMemory(authData);
        }

        if (await flow.CompleteAsync(_reader, _writer, long.MaxValue, cancellationToken).ConfigureAwait(false) is { } refused)
        {
            throw ServerErrors.ConnectFailure(refused, _options);
        }

        SessionValues values = await SessionSetup.RunAsync(this, cancellationToken).ConfigureAwait(false);
        RollbackOnTimeout = values.RollbackOnTimeout;
        MaxAllowedPacket = values.MaxAllowedPacket;
        ActivateAllRolesOnLogin = values.ActivateAllRolesOnLogin;
    }

    private async ValueTask SendAsync(ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
    {
        LastSessionState.Clear();
        _options.WriteObserver?.Invoke(bytes);
        try
        {
            await _stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
            await _stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (IOException e)
        {
            _broken = true;
            throw new DatabaseConnectionException(
                "The connection to the server broke while writing.",
                isTransient: true,
                outcomeUnknown: false,
                e
            );
        }
    }

    private static async Task<Socket> ConnectAsync(
        string server,
        int port,
        int? bufferSize,
        Func<string, CancellationToken, Task<IPAddress[]>> resolver,
        CancellationToken cancellationToken
    )
    {
        IPAddress[] addresses;
        try
        {
            addresses = await resolver(server, cancellationToken).ConfigureAwait(false);
        }
        catch (SocketException e)
        {
            throw new DatabaseConnectionException(
                $"Could not resolve the server {server}: {e.SocketErrorCode.ToString()}.",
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

        string reason = last is null ? "the server name resolves to no address" : last.SocketErrorCode.ToString();
        throw new DatabaseConnectionException(
            string.Create(CultureInfo.InvariantCulture, $"Could not connect to {server}:{port}: {reason}."),
            isTransient: true,
            outcomeUnknown: false,
            last
        );
    }

    private void Close()
    {
        Volatile.Write(ref _disposed, 1);
        _cancellation.Dispose();
        _stream.Dispose();
        _reader.Dispose();
        _writer.Dispose();
    }

    // One command's answer: the server's ERR, or null and the affected counts of its results.
    internal readonly record struct Answer(ErrPacket? Error, long AffectedRows);

    // A prepare's answer: the server's ERR, or null with the statement's id and parameter count.
    private readonly record struct PrepareAnswer(ErrPacket? Error, uint StatementId, int ParameterCount);

    // One distinct statement text of a batch: the caller index of its first occurrence, whether any occurrence carries
    // parameters, its entry once cached or prepared, and the refusal of its last prepare.
    private sealed class BatchSlot(int first, PreparedStatements.Entry? entry)
    {
        internal int First { get; } = first;

        internal bool HasParameters { get; set; }

        internal PreparedStatements.Entry? Entry { get; set; } = entry;

        internal ErrPacket? Error { get; set; }
    }

    // MySQL's answer count for BoundedSend: one final answer per command written (none for COM_STMT_CLOSE), the
    // commands' answers first and the COM_STMT_PREPARE answers after them.
    private readonly struct AnswerCount(PacketReader reader, int results, int prepares) : IPipelineReadAhead
    {
        public bool ReadsAhead => results + prepares > 0;

        public bool Done => reader.AnswersAhead >= results + prepares || !reader.CanReadAhead;

        public void Begin() => reader.BeginReadAhead(results, prepares);

        public ValueTask<int> ReadAheadAsync() => reader.ReadAheadAsync();

        public void Adopt(Task<int> read) => reader.Adopt(read);
    }
}
