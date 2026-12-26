using System.Buffers.Binary;
using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using Darkraise.Data.Drivers.SqlServer.Authentication;
using Darkraise.Data.Drivers.SqlServer.Protocol;

namespace Darkraise.Data.Drivers.SqlServer;

// One TDS session (spec §3.2): TCP, pre-login and TLS (TLS inside pre-login packets, or TLS first under Strict), LOGIN7,
// then the session check. No login leaves without TLS: under Optional a server answering ENCRYPT_OFF gets a TLS handshake
// for LOGIN7 alone.
[Experimental("DRDATA001")]
internal sealed class SqlServerConnection : DatabaseConnection
{
    private const int MinimumProductMajor = 13;
    private const int MinimumPacketSize = 512;
    private const int MaximumPacketSize = 32768;
    private const string SessionCheckSql = "SELECT @@OPTIONS";
    private const int ImplicitTransactionsOption = 2;
    private const int NoCountOption = 512;

    private readonly SqlServerSourceOptions _options;

    // Null on a connection over a stream (ForStream).
    private readonly Socket? _socket;
    private readonly Stream _network;
    private readonly TdsPacketWriter _writer;
    private readonly TdsPacketReader _packets;
    private readonly TokenReader _tokens;
    private readonly Attention _attention;
    private SslStream? _tls;
    private Stream _stream;
    private int _disposed;
    private volatile bool _broken;

    // The reader whose response is still being read; a request waits for none, so another is refused meanwhile.
    private SqlServerRowReader? _reader;
    private long _transactionDescriptor;
    private SqlServerTransaction? _transaction;
    private readonly long _openedAt;
    private readonly SessionReset _reset = new();
    private int _lease;

    private SqlServerConnection(Socket socket, SqlServerSourceOptions options)
        : this(socket, new NetworkStream(socket, ownsSocket: true), options) { }

    private SqlServerConnection(Socket? socket, Stream network, SqlServerSourceOptions options)
    {
        _options = options;
        _socket = socket;
        _network = network;
        _stream = _network;
        _writer = new TdsPacketWriter(TlsPreLoginStream.HandshakePacketSize);
        _packets = new TdsPacketReader(_network, TlsPreLoginStream.HandshakePacketSize);
        _tokens = new TokenReader(_packets, options.Limits);
        _attention = new Attention(this);
        _openedAt = (options.TimeForTest ?? TimeProvider.System).GetTimestamp();
    }

    internal LoginAck LoginAck { get; private set; }

    internal string? Database { get; private set; }

    internal string? Language { get; private set; }

    internal Collation? Collation { get; private set; }

    internal int PacketSize => _writer.PacketSize;

    // True once TLS protects the whole session; false under login-only encryption.
    internal bool EncryptsSession { get; private set; }

    internal IPEndPoint? RemoteEndPoint => _socket?.RemoteEndPoint as IPEndPoint;

    internal SqlServerSourceOptions Options => _options;

    internal Attention Attention => _attention;

    internal int Lease => _lease;

    // The Kind a datetime2 column reads as: Unspecified for every rent, Utc while the ORM's SQL Server provider holds the
    // connection, whose datetime2 columns hold UTC. A datetime, smalldatetime or date column keeps Unspecified.
    internal DateTimeKind DateTimeReadKind { get; set; }

    // Whether a decimal with more digits than System.Decimal holds reads rounded, as C#'s decimal arithmetic rounds:
    // false for every rent, true while the ORM's SQL Server provider holds the connection, whose computed products and
    // quotients can carry 38 digits. A value too large for System.Decimal still refuses.
    internal bool RoundsDecimals { get; set; }

    // The physical connection behind what OpenConnectionAsync returned: the connection itself, or a pooled rent's.
    internal static SqlServerConnection? Of(DatabaseConnection connection) =>
        connection switch
        {
            SqlServerConnection direct => direct,
            SqlServerLease lease => lease.Connection,
            _ => connection.Inner is { } inner ? Of(inner) : null,
        };

    // A timeout or the token fired for the request in flight; the reader checks it after every token it waited for.
    internal bool AttentionFired => _attention.Fired;

    // The descriptor of the transaction the latest ENVCHANGE began, 0 after a commit, rollback or end; every request's
    // ALL_HEADERS carries it.
    internal long TransactionDescriptor => _transactionDescriptor;

    internal override bool IsBroken => _broken || Volatile.Read(ref _disposed) != 0;

    internal static async ValueTask<SqlServerConnection> OpenAsync(
        SqlServerSourceOptions options,
        CancellationToken cancellationToken
    )
    {
        SqlServerConnection connection;
        try
        {
            connection = await OpenCoreAsync(options, cancellationToken).ConfigureAwait(false);
        }
        catch (DatabaseException e)
        {
            DriverLog.OpenFailed(options, e);
            throw;
        }

        DriverLog.Opened(options, connection.EncryptsSession);
        return connection;
    }

    private static async ValueTask<SqlServerConnection> OpenCoreAsync(
        SqlServerSourceOptions options,
        CancellationToken cancellationToken
    )
    {
        ServerAddress address = options.Address;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (options.ConnectTimeout > TimeSpan.Zero)
        {
            timeout.CancelAfter(options.ConnectTimeout);
        }

        try
        {
            Socket socket = await ConnectAsync(address, options, timeout.Token).ConfigureAwait(false);
            var connection = new SqlServerConnection(socket, options);
            try
            {
                await connection.StartAsync(address, timeout.Token).ConfigureAwait(false);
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
                    $"Could not open a connection to {address.Host}:{address.Port} within the Connect Timeout of {options.ConnectTimeout.TotalSeconds:0.###} s."
                ),
                isTransient: true,
                outcomeUnknown: false,
                e
            );
        }
        catch (DatabaseProtocolException e)
        {
            throw new DatabaseConnectionException(e.Message, isTransient: false, outcomeUnknown: false, e);
        }
        catch (DatabaseConnectionException e) when (e.OutcomeUnknown)
        {
            // Nothing the caller sent was applied: the session did not exist yet.
            throw new DatabaseConnectionException(e.Message, isTransient: e.IsTransient, outcomeUnknown: false, e);
        }
        catch (Exception e) when (e is IOException or SocketException)
        {
            throw new DatabaseConnectionException(
                "The connection to the server broke before the login completed.",
                isTransient: true,
                outcomeUnknown: false,
                e
            );
        }
    }

    public override DatabaseCommand CreateCommand(string sql)
    {
        ArgumentNullException.ThrowIfNull(sql);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        return new SqlServerCommand(this, sql);
    }

    public override DatabaseBatch CreateBatch()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        return new SqlServerBatch(this);
    }

    // Refused before any I/O while a transaction is open, the driver's or a caller's raw BEGIN TRANSACTION (spec §3.4).
    public override async ValueTask<DatabaseTransaction> BeginTransactionAsync(
        IsolationLevel isolationLevel,
        CancellationToken cancellationToken = default
    )
    {
        string? level = isolationLevel switch
        {
            IsolationLevel.Unspecified => null,
            IsolationLevel.ReadUncommitted => "READ UNCOMMITTED",
            IsolationLevel.ReadCommitted => "READ COMMITTED",
            IsolationLevel.RepeatableRead => "REPEATABLE READ",
            IsolationLevel.Serializable => "SERIALIZABLE",
            IsolationLevel.Snapshot => "SNAPSHOT",
            IsolationLevel.Chaos => throw new NotSupportedException("SQL Server does not support the Chaos isolation level."),
            _ => throw new ArgumentOutOfRangeException(
                nameof(isolationLevel),
                isolationLevel,
                "The value is not an IsolationLevel."
            ),
        };
        CheckReady();
        if (_transaction is not null || _transactionDescriptor != 0)
        {
            throw new InvalidOperationException(
                _transaction is not null
                    ? "A transaction is already open on this connection."
                    : "A transaction the caller began with BEGIN TRANSACTION is open on this connection; commit or roll it back first."
            );
        }

        await BeginDriverTransactionAsync(level, cancellationToken).ConfigureAwait(false);
        var transaction = new SqlServerTransaction(this, level is not null);
        _transaction = transaction;
        return transaction;
    }

    // The begin request of a driver transaction, an explicit one or the wrap. A begin request that stopped before its last
    // statement is followed by the rollback request, which undoes what ran.
    internal async ValueTask BeginDriverTransactionAsync(string? level, CancellationToken cancellationToken)
    {
        DriverResult result = await RunDriverRequestAsync(SqlServerTransaction.BeginRequest(level), cancellationToken)
            .ConfigureAwait(false);
        if (result.Interrupted is not null || result.Error is not null || _transactionDescriptor == 0)
        {
            await SettleEndAsync(SqlServerTransaction.RollbackRequest(level is not null), force: true).ConfigureAwait(false);
            throw result.Interrupted
                ?? (Exception)(
                    result.Error is { } error
                        ? ServerErrors.ToException(error, _options, statementIndex: null)
                        : new DatabaseException(
                            "The server ran the begin request without beginning a transaction.",
                            isTransient: false,
                            outcomeUnknown: false
                        )
                );
        }
    }

    internal bool IsCurrent(SqlServerTransaction transaction) => ReferenceEquals(_transaction, transaction);

    internal void EndTransaction(SqlServerTransaction transaction)
    {
        if (ReferenceEquals(_transaction, transaction))
        {
            _transaction = null;
        }
    }

    // One of the driver's own requests (a begin, commit or rollback request) as a SQL batch, read to its final DONE.
    // Its transaction ENVCHANGEs are the ones it asked for, so they mark no transaction lost. Bounded by Command Timeout
    // and the token: an acknowledged attention returns the timeout or cancellation in Interrupted, and the caller sends
    // the follow-up rollback request (spec §3.4 Transactions).
    internal async ValueTask<DriverResult> RunDriverRequestAsync(string sql, CancellationToken cancellationToken)
    {
        CheckRequestReady(cancellationToken);
        DriverLog.Executing(_options, sql, parameters: null);
        RequestWriter.WriteSqlBatch(_writer, _transactionDescriptor, sql, _reset.Bit);
        BeginRequest(timeout: null);
        try
        {
            await WriteRequestAsync(cancellationToken).ConfigureAwait(false);
            return await ReadDriverResponseAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            EndRequest();
        }
    }

    private async ValueTask<DriverResult> ReadDriverResponseAsync(CancellationToken cancellationToken)
    {
        ErrorToken? error = null;
        bool committed = false;
        try
        {
            await StartResponseAsync(cancellationToken).ConfigureAwait(false);
            while (true)
            {
                byte token = await _tokens.NextTokenAsync(long.MaxValue, cancellationToken).ConfigureAwait(false);
                switch (token)
                {
                    case TokenType.EnvChange:
                        EnvChange change = _tokens.EnvChange;
                        committed |= change.Type == EnvChangeType.CommitTransaction;
                        KeepEnvChange(change, PacketSize);
                        break;
                    case TokenType.Error:
                        error ??= _tokens.Message;
                        break;
                    case TokenType.Info:
                        DriverLog.Info(_options, _tokens.Message);
                        break;
                    case TokenType.Done:
                    case TokenType.DoneProc:
                    case TokenType.DoneInProc:
                        ushort status = _tokens.Done.Status;
                        if ((status & DoneStatus.Attention) != 0)
                        {
                            AcknowledgeAttention();
                            return new DriverResult(error, committed, _attention.Outcome(outcomeUnknown: false));
                        }

                        if (token != TokenType.DoneInProc && (status & DoneStatus.More) == 0)
                        {
                            if (error is not null && ServerErrors.EndsSession(error))
                            {
                                Break();
                                return new DriverResult(error, committed, null);
                            }

                            if (_attention.Fired)
                            {
                                await ReadAttentionAckAsync().ConfigureAwait(false);
                                return new DriverResult(error, committed, _attention.Outcome(outcomeUnknown: false));
                            }

                            return new DriverResult(error, committed, null);
                        }

                        break;
                    default:
                        throw new DatabaseProtocolException(
                            $"The server sent a {TokenType.Name(token)} token in its answer to a transaction request."
                        );
                }
            }
        }
        catch (Exception e)
        {
            Exception? failure = _attention.Failed(e, messageCompleted: true);
            Break();
            if (failure is null)
            {
                throw;
            }

            throw failure;
        }
    }

    // After an end request, and after a begin request that stopped early (force): one rollback request when forced or
    // when the descriptor is not 0, then the connection breaks if the descriptor is still not 0, since a transaction
    // the driver cannot end would reach the next renter. The rollback request's own error is not the caller's, and a
    // timeout or cancellation of the caller's never reaches it; one that times out itself breaks the connection.
    internal async ValueTask SettleEndAsync(string rollback, bool force = false)
    {
        if ((force || _transactionDescriptor != 0) && !IsBroken)
        {
            DriverResult result = await RunDriverRequestAsync(rollback, CancellationToken.None).ConfigureAwait(false);
            if (result.Interrupted is not null)
            {
                Break();
            }
        }

        if (_transactionDescriptor != 0)
        {
            Break();
        }
    }

    // A caller's script as one SQL batch at session scope (spec §3.4 Scripts). Outside any transaction it runs in the
    // wrap whatever its statement count, so its DML is all-or-nothing; a statement SQL Server refuses inside a
    // transaction (CREATE DATABASE, BACKUP, RECONFIGURE) therefore fails with 226. Rows are read and dropped. The wrap
    // sees every commit inside the script, so mayCommitUnseen adds nothing.
    internal override async ValueTask<long> ExecuteScriptAsync(
        string sql,
        bool mayCommitUnseen,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(sql);
        CheckReady();
        _transaction?.State.Check();
        cancellationToken.ThrowIfCancellationRequested();
        BatchWrap? wrap = InTransaction
            ? null
            : await BatchWrap.BeginAsync(this, "script", cancellationToken).ConfigureAwait(false);
        try
        {
            DriverLog.Executing(_options, sql, parameters: null);
            RequestWriter.WriteSqlBatch(_writer, _transactionDescriptor, sql, _reset.Bit);
            BeginRequest(timeout: null);
            await WriteRequestAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            EndRequest();
            if (wrap is not null)
            {
                await wrap.AbandonAsync().ConfigureAwait(false);
            }

            throw;
        }

        await StartResponseAsync(cancellationToken).ConfigureAwait(false);
        var reader = new SqlServerRowReader(this, _tokens, batch: false, wrap);
        _reader = reader;
        await reader.StartAsync(cancellationToken).ConfigureAwait(false);
        return await SqlServerCommand.SumAffectedAsync(reader, cancellationToken).ConfigureAwait(false);
    }

    // A driver transaction, or a caller's raw BEGIN TRANSACTION, is open.
    internal bool InTransaction => _transaction is not null || _transactionDescriptor != 0;

    // Idle as the pool hands connections out: no reader open, no transaction open, not broken (the idle rule).
    internal bool IsIdle => !IsBroken && _reader is null && !InTransaction;

    // A lease's return: a session that ran a request since its last reset owes the next rent's first request the reset.
    internal void Returned()
    {
        _lease++;
        _reset.Returned();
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

    // The idle rule on a return to the pool (spec §3.5): an open reader is drained within MaxDrainBytes and Cancellation
    // Timeout, past either ATTENTION goes out (the reader's DisposeAsync); then a transaction still open, the driver's
    // or a caller's raw BEGIN TRANSACTION, is rolled back with the rollback request, at the return and not on the next
    // use; a connection whose rollback request fails, or leaves a transaction open, is broken. Returns whether the
    // connection is idle.
    internal async ValueTask<bool> ReturnToIdleAsync()
    {
        _reset.Returning = true;
        try
        {
            if (_reader is { } reader)
            {
                try
                {
                    await reader.DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception e) when (e is DatabaseException or OperationCanceledException)
                {
                    // The unread batch's commit request failed; the wrap's end still rolled back or broke the connection.
                    DriverLog.AbandonedReaderFailed(_options, e);
                }
            }

            if (!IsBroken && InTransaction)
            {
                // A driver transaction's own rollback request restores the level its begin request set, which the next
                // rent's reset keeps (SQL Server 2022 and 2025 keep a session-scope level across RESETCONNECTION); a raw BEGIN TRANSACTION set none.
                string rollback = _transaction?.RollbackSql ?? SqlServerTransaction.RollbackRequest(levelSet: false);
                _transaction = null;
                WrapState = null;
                try
                {
                    await SettleEndAsync(rollback, force: true).ConfigureAwait(false);
                }
                catch (Exception e) when (e is DatabaseException or OperationCanceledException or InvalidOperationException)
                {
                    Break();
                }
            }
        }
        finally
        {
            _reset.Returning = false;
        }

        return IsIdle;
    }

    // Why the pool must not hand the connection out: it broke, it is older than Connection Lifetime, or it is readable
    // while idle (the server closed it, or sent a token nobody asked for). The readability check waits for an idle
    // connection: a connection returned with an unread reader is drained first.
    internal bool Unusable([NotNullWhen(true)] out string? reason)
    {
        reason =
            _broken ? "the connection broke"
            : Volatile.Read(ref _disposed) != 0 ? "the connection was closed"
            : _options.ConnectionLifetime > TimeSpan.Zero
            && (_options.TimeForTest ?? TimeProvider.System).GetElapsedTime(_openedAt) >= _options.ConnectionLifetime
                ? "connection lifetime"
            : null;
        if (reason is not null || _reader is not null)
        {
            return reason is not null;
        }

        try
        {
            // The token reader consumes a response's last token lazily, so buffered bytes do not mean unsolicited ones.
            if (_socket is not null && _socket.Poll(0, SelectMode.SelectRead))
            {
                reason = _socket.Available == 0 ? "closed by the server" : "the server sent data while it was idle";
            }
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException)
        {
            reason = "its socket failed";
        }

        return reason is not null;
    }

    // The bytes of the current response message read so far; the reader's drain counts against MaxDrainBytes with it.
    internal long ResponsePosition => _packets.MessagePosition;

    // Starts reading a response. Spec §3.5: the answer to a request that carried RESETCONNECTION must begin with the
    // reset acknowledgement (ENVCHANGE 18); without it the session's state is unknown, the connection is broken and
    // the command fails with OutcomeUnknown. An attention that fired while that request was being written ended it
    // with Ignore, so the server dropped it, reset included, and the failure is the timeout or cancellation's.
    private async ValueTask StartResponseAsync(CancellationToken cancellationToken)
    {
        try
        {
            _tokens.StartMessage(PacketType.TabularResult);
        }
        catch (DatabaseProtocolException)
        {
            Break();
            throw;
        }

        if (!_reset.Awaiting)
        {
            return;
        }

        byte token;
        try
        {
            token = await _tokens.NextTokenAsync(long.MaxValue, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            _reset.Answered(acknowledged: false);
            Exception? failure = _attention.Failed(e, messageCompleted: true);
            Break();
            if (failure is null)
            {
                throw;
            }

            throw failure;
        }

        bool acknowledged = token == TokenType.EnvChange && _tokens.EnvChange.Type == EnvChangeType.ResetAck;
        _reset.Answered(acknowledged);
        if (acknowledged)
        {
            return;
        }

        Break();
        var missing = new DatabaseConnectionException(
            "The server's answer to a request that reset the session did not begin with the reset acknowledgement; the connection is closed.",
            isTransient: false,
            outcomeUnknown: true
        );
        throw (_attention.Fired ? _attention.Failed(missing, messageCompleted: false) : null) ?? missing;
    }

    public override ValueTask DisposeAsync()
    {
        Close();
        return ValueTask.CompletedTask;
    }

    // Sends one command (an RPC to sp_executesql with parameters, a SQL batch without) and reads its response up to
    // the first result.
    internal async ValueTask<SqlServerRowReader> ExecuteAsync(
        string sql,
        SqlServerParameterWriter parameters,
        TimeSpan? timeout,
        bool commitsUnseen,
        CancellationToken cancellationToken
    )
    {
        CheckReady();
        _transaction?.State.Check();
        cancellationToken.ThrowIfCancellationRequested();
        DriverLog.Executing(_options, sql, parameters);
        if (parameters.Count == 0)
        {
            RequestWriter.WriteSqlBatch(_writer, _transactionDescriptor, sql, _reset.Bit);
        }
        else
        {
            RequestWriter.WriteRpc(_writer, _transactionDescriptor, Collation, sql, parameters, _reset.Bit);
        }

        BeginRequest(timeout);
        try
        {
            await WriteRequestAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            EndRequest();
            throw;
        }

        await StartResponseAsync(cancellationToken).ConfigureAwait(false);
        var reader = new SqlServerRowReader(this, _tokens, commitsUnseen: commitsUnseen);
        _reader = reader;
        await reader.StartAsync(cancellationToken).ConfigureAwait(false);
        return reader;
    }

    // Sends a batch as one RPC message of sp_executesql calls and reads its response up to the first result. Outside any
    // transaction (no driver transaction and the descriptor 0) a batch of two or more statements, or an atomic one, runs
    // in the wrap: the begin request first, the commit or rollback request once the reader has read the response to its
    // end.
    internal async ValueTask<SqlServerRowReader> ExecuteBatchAsync(
        IReadOnlyList<(string Sql, SqlServerParameterWriter Parameters)> statements,
        bool atomic,
        CancellationToken cancellationToken
    )
    {
        if (statements.Count == 0)
        {
            throw new InvalidOperationException("The batch holds no statement; add one with Add first.");
        }

        CheckReady();
        _transaction?.State.Check();
        cancellationToken.ThrowIfCancellationRequested();
        // WriteRpcBatch checks the parameters again; checking first keeps a refused batch from beginning the wrap.
        for (int i = 0; i < statements.Count; i++)
        {
            RequestWriter.CheckParameters(statements[i].Parameters);
        }

        BatchWrap? wrap =
            (atomic || statements.Count > 1) && !InTransaction
                ? await BatchWrap.BeginAsync(this, "batch", cancellationToken).ConfigureAwait(false)
                : null;
        try
        {
            for (int i = 0; i < statements.Count; i++)
            {
                DriverLog.Executing(_options, statements[i].Sql, statements[i].Parameters);
            }

            RequestWriter.WriteRpcBatch(_writer, _transactionDescriptor, Collation, statements, _reset.Bit);
            BeginRequest(timeout: null);
            await WriteRequestAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            EndRequest();
            if (wrap is not null)
            {
                await wrap.AbandonAsync().ConfigureAwait(false);
            }

            throw;
        }

        await StartResponseAsync(cancellationToken).ConfigureAwait(false);
        var reader = new SqlServerRowReader(this, _tokens, batch: true, wrap);
        _reader = reader;
        await reader.StartAsync(cancellationToken).ConfigureAwait(false);
        return reader;
    }

    internal void ReaderEnded(SqlServerRowReader reader)
    {
        if (ReferenceEquals(_reader, reader))
        {
            _reader = null;
            EndRequest();
        }
    }

    // The session is out of step with the server and is closed when it goes back to the pool.
    internal void Break()
    {
        _broken = true;
        _reader = null;
        EndRequest();
    }

    // Closes the socket under a read or write that a fired attention can no longer end in time: the pending call fails
    // and the connection is broken.
    internal void Abort()
    {
        _broken = true;
        try
        {
            _socket?.Shutdown(SocketShutdown.Both);
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException)
        {
            // Already closed.
        }

        _network.Dispose();
    }

    // A timeout or a cancellation of the request in flight, a read being pending: one ATTENTION packet on the same
    // connection. A write that fails closes the socket, so the read waiting for the acknowledgement fails too.
    internal async Task SendAttentionAsync()
    {
        try
        {
            ReadOnlyMemory<byte> packet = PacketHeader(PacketType.Attention, PacketStatus.EndOfMessage, 0, 1);
            _options.WriteObserver?.Invoke(packet);
            await _stream.WriteAsync(packet).ConfigureAwait(false);
            await _stream.FlushAsync().ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException or InvalidOperationException)
        {
            Abort();
        }
    }

    // Reads the messages after a request's response up to the DONE that carries Attention, applying their ENVCHANGEs
    // and dropping everything else: the request ended before the attention reached the server, which still answers it.
    internal async ValueTask ReadAttentionAckAsync()
    {
        while (true)
        {
            _tokens.StartMessage(PacketType.TabularResult);
            while (true)
            {
                byte token = await _tokens.NextTokenAsync(long.MaxValue, CancellationToken.None).ConfigureAwait(false);
                if (token == TokenType.EnvChange)
                {
                    KeepEnvChange(_tokens.EnvChange, PacketSize);
                }
                else if (token is TokenType.Done or TokenType.DoneProc or TokenType.DoneInProc)
                {
                    ushort status = _tokens.Done.Status;
                    if ((status & DoneStatus.Attention) != 0)
                    {
                        _attention.Acknowledge();
                        return;
                    }

                    if (token != TokenType.DoneInProc && (status & DoneStatus.More) == 0)
                    {
                        break;
                    }
                }
            }
        }
    }

    // A DONE that carries Attention acknowledges the ATTENTION the request in flight sent; one the driver never sent
    // means the server is out of step with the session.
    internal void AcknowledgeAttention()
    {
        if (!_attention.Fired)
        {
            throw new DatabaseProtocolException("The server acknowledged an attention the driver did not send.");
        }

        _attention.Acknowledge();
    }

    // Marks the driver transaction (an explicit one or the wrap) interrupted by an acknowledged attention.
    internal void Interrupt(int statementIndex) => (_transaction?.State ?? WrapState)?.Interrupt(statementIndex);

    // A request is about to be written: its timeout (Command Timeout when null; zero means none) and the token bound
    // every wait until its response has been read to its end.
    private void BeginRequest(TimeSpan? timeout)
    {
        TimeSpan bound = timeout ?? _options.CommandTimeout;
        // Zero means none, and so does a bound past what a timer accepts (uint.MaxValue - 1 milliseconds, about 49.7 days).
        _attention.Begin(bound > TimeSpan.Zero && bound.TotalMilliseconds < uint.MaxValue - 1 ? bound : Timeout.InfiniteTimeSpan);
        _packets.Wait = _attention;
    }

    private void EndRequest()
    {
        _attention.End();
        _packets.Wait = null;
    }

    // The state of the wrap in progress, observed as a driver transaction's is.
    internal TransactionState? WrapState { get; set; }

    // An ENVCHANGE in the response to a caller's request: a commit, rollback or end there was not the driver's, so it
    // marks the driver transaction (an explicit one or the wrap) lost at the given statement.
    internal void ApplyEnvChange(EnvChange change, int statementIndex, ErrorToken? cause)
    {
        KeepEnvChange(change, PacketSize);
        if (
            (_transaction?.State ?? WrapState) is { } state
            && change.Type
                is EnvChangeType.CommitTransaction
                    or EnvChangeType.RollbackTransaction
                    or EnvChangeType.TransactionEnded
        )
        {
            state.Observe(change.Type, statementIndex, cause);
        }
    }

    internal void CheckRequestReady(CancellationToken cancellationToken)
    {
        CheckReady();
        cancellationToken.ThrowIfCancellationRequested();
    }

    private void CheckReady()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (_broken)
        {
            throw new InvalidOperationException("The connection broke; it cannot run another command.");
        }

        if (_reader is not null)
        {
            throw new InvalidOperationException(
                "A reader is open on this connection: read it to its end or dispose it before running another command."
            );
        }
    }

    internal void Close()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _attention.Dispose();
        _tls?.Dispose();
        _network.Dispose();
        _tokens.Dispose();
        _packets.Dispose();
        _writer.Dispose();
        DriverLog.Closed(_options);
    }

    private async ValueTask StartAsync(ServerAddress address, CancellationToken cancellationToken)
    {
        bool loginOnly = false;
        if (_options.Encrypt == SqlServerEncrypt.Strict)
        {
            // TDS 8.0: TLS first; the pre-login answer's ENCRYPTION value is not a negotiation and is ignored.
            UseTls(
                await SqlServerTls
                    .AuthenticateAsync(_network, _options, address, strict: true, cancellationToken)
                    .ConfigureAwait(false)
            );
            await PreLoginAsync(address, strict: true, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            PreLoginAnswer answer = await PreLoginAsync(address, strict: false, cancellationToken).ConfigureAwait(false);
            loginOnly = SqlServerTls.IsLoginOnly(_options.Encrypt, answer.Encryption!.Value, address);
            var framing = new TlsPreLoginStream(_network);
            UseTls(
                await SqlServerTls
                    .AuthenticateAsync(framing, _options, address, strict: false, cancellationToken)
                    .ConfigureAwait(false)
            );
            framing.Framing = false;
        }

        EncryptsSession = !loginOnly;

        IIntegratedAuthenticator? authenticator = null;
        try
        {
            if (_options.IntegratedSecurity)
            {
                string spn = await ServicePrincipalName.ForAsync(_options, address, cancellationToken).ConfigureAwait(false);
                authenticator = Negotiate(() => (_options.AuthenticatorFactory ?? NegotiateAuthenticator.Create)(spn));
            }

            await LoginAsync(address, authenticator, loginOnly, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            authenticator?.Dispose();
        }

        await CheckSessionAsync(cancellationToken).ConfigureAwait(false);
    }

    // A connection over a stream already past the login, at the options' packet size; tests and fuzz targets script the
    // server. No socket: the idle check sees no unsolicited data.
    internal static SqlServerConnection ForStream(Stream stream, SqlServerSourceOptions options)
    {
        var connection = new SqlServerConnection(null, stream, options);
        connection._writer.PacketSize = options.PacketSize;
        connection._packets.PacketSize = options.PacketSize;
        return connection;
    }

    // The login after TLS on a ForStream connection, as StartAsync runs it: LOGIN7, its answer, the session check.
    internal async ValueTask LoginForTestAsync(IIntegratedAuthenticator? authenticator, CancellationToken cancellationToken)
    {
        _writer.PacketSize = TlsPreLoginStream.HandshakePacketSize;
        _packets.PacketSize = TlsPreLoginStream.HandshakePacketSize;
        await LoginAsync(_options.Address, authenticator, loginOnly: false, cancellationToken).ConfigureAwait(false);
        await CheckSessionAsync(cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask LoginAsync(
        ServerAddress address,
        IIntegratedAuthenticator? authenticator,
        bool loginOnly,
        CancellationToken cancellationToken
    )
    {
        ReadOnlyMemory<byte> firstToken = authenticator is null ? default : NextToken(authenticator, []);
        _writer.Begin(PacketType.Login7);
        Login7.Write(_writer, LoginRequest(address), firstToken.Span);
        await SendCredentialAsync(cancellationToken).ConfigureAwait(false);
        if (loginOnly)
        {
            // TDS login-only encryption: the rest of the session runs in plaintext on the socket.
            _stream = _network;
            _packets.UseStream(_network);
        }

        int packetSize = await ReadLoginAsync(authenticator, cancellationToken).ConfigureAwait(false);
        _writer.PacketSize = packetSize;
        _packets.PacketSize = packetSize;
    }

    // No token reaches a message or a log line: the status code alone names the failure.
    private static ReadOnlyMemory<byte> NextToken(IIntegratedAuthenticator authenticator, ReadOnlySpan<byte> serverToken)
    {
        NegotiateAuthenticationStatusCode status = default;
        byte[] server = serverToken.ToArray();
        ReadOnlyMemory<byte> token = Negotiate(() => authenticator.Next(server, out status));
        return status is NegotiateAuthenticationStatusCode.Completed or NegotiateAuthenticationStatusCode.ContinueNeeded
            ? token
            : throw new DatabaseConnectionException(
                $"Integrated Security failed: the Negotiate exchange returned {status}.",
                isTransient: false,
                outcomeUnknown: false
            );
    }

    // The Negotiate package throws for a missing library, an unusable credential or a call on a finished context; the
    // exception type alone is named, as no token or credential may reach a message.
    private static T Negotiate<T>(Func<T> step)
    {
        try
        {
            return step();
        }
        catch (Exception e) when (e is not (DatabaseException or OperationCanceledException))
        {
            throw new DatabaseConnectionException(
                $"Integrated Security failed: the Negotiate package threw {e.GetType().Name}.",
                isTransient: false,
                outcomeUnknown: false,
                e
            );
        }
    }

    private async ValueTask<PreLoginAnswer> PreLoginAsync(ServerAddress address, bool strict, CancellationToken cancellationToken)
    {
        _writer.Begin(PacketType.PreLogin);
        PreLoginMessage.Write(
            _writer,
            SqlServerTls.Offer(_options.Encrypt),
            address.Instance ?? "",
            0,
            Guid.NewGuid(),
            Guid.NewGuid()
        );
        await WriteAsync(_writer.Complete(), cancellationToken).ConfigureAwait(false);
        ReadOnlyMemory<byte> message = await _packets
            .ReadMessageAsync(PacketType.TabularResult, TlsPreLoginStream.HandshakePacketSize, long.MaxValue, cancellationToken)
            .ConfigureAwait(false);
        PreLoginAnswer answer = PreLoginMessage.Parse(message.Span, strict);
        if (address.Instance is { } instance && !answer.InstanceAcknowledged)
        {
            throw new DatabaseConnectionException(
                $"The server at {address.Host}:{address.Port} did not acknowledge the instance name {instance}.",
                isTransient: false,
                outcomeUnknown: false
            );
        }

        return answer;
    }

    private void UseTls(SslStream tls)
    {
        _tls = tls;
        _stream = tls;
        _packets.UseStream(tls);
    }

    private Login7Request LoginRequest(ServerAddress address) =>
        new(
            SqlServerTls.LoginVersion(_options.Encrypt),
            _options.PacketSize,
            _options.WorkstationId ?? "",
            _options.UserId ?? "",
            _options.Password ?? "",
            _options.ApplicationName ?? "",
            address.Host,
            _options.CurrentLanguage ?? "",
            _options.InitialCatalog ?? "",
            IntegratedSecurity: _options.IntegratedSecurity
        );

    // Reads the login's answer to its final DONE, answering each SSPI token with an SSPI message; returns the packet size
    // the server acknowledged.
    private async ValueTask<int> ReadLoginAsync(IIntegratedAuthenticator? authenticator, CancellationToken cancellationToken)
    {
        int packetSize = _writer.PacketSize;
        bool acknowledged = false;
        ErrorToken? error = null;
        _tokens.StartMessage(PacketType.TabularResult);
        while (true)
        {
            byte token = await _tokens.NextTokenAsync(long.MaxValue, cancellationToken).ConfigureAwait(false);
            switch (token)
            {
                case TokenType.LoginAck:
                    CheckLoginAck(_tokens.LoginAck, SqlServerTls.LoginVersion(_options.Encrypt));
                    LoginAck = _tokens.LoginAck;
                    acknowledged = true;
                    break;
                case TokenType.EnvChange:
                    packetSize = KeepEnvChange(_tokens.EnvChange, packetSize);
                    break;
                case TokenType.Error:
                    error ??= _tokens.Message;
                    break;
                case TokenType.Done:
                case TokenType.DoneProc:
                case TokenType.DoneInProc:
                    if ((_tokens.Done.Status & DoneStatus.More) != 0)
                    {
                        break;
                    }

                    if (error is not null)
                    {
                        throw ServerErrors.LoginFailure(error, _options, "The server refused the login");
                    }

                    return acknowledged
                        ? packetSize
                        : throw new DatabaseProtocolException("The server ended the login without a LOGINACK.");
                case TokenType.Sspi when authenticator is not null:
                    // The token must end the server's message: the answer is the client's next message.
                    if (!_tokens.TokenEndsMessage)
                    {
                        throw new DatabaseProtocolException(
                            "The server sent an SSPI token that does not end its message in its answer to the login."
                        );
                    }

                    // SQL Server follows its final token with LOGINACK without waiting, so an empty answer
                    // would reach it as a stray request.
                    ReadOnlyMemory<byte> answer = NextToken(authenticator, _tokens.SspiData);
                    if (!answer.IsEmpty)
                    {
                        _writer.Begin(PacketType.Sspi);
                        _writer.Reserve(answer.Length);
                        _writer.Write(answer.Span);
                        await SendCredentialAsync(cancellationToken).ConfigureAwait(false);
                    }

                    _tokens.StartMessage(PacketType.TabularResult);
                    break;
                case TokenType.Info:
                    DriverLog.Info(_options, _tokens.Message);
                    break;
                case TokenType.FeatureExtAck:
                    break;
                default:
                    throw new DatabaseProtocolException(
                        $"The server sent a {TokenType.Name(token)} token in its answer to the login."
                    );
            }
        }
    }

    private static void CheckLoginAck(LoginAck ack, uint requested)
    {
        if (ack.TdsVersion != requested)
        {
            throw new DatabaseConnectionException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The server answered with TDS version 0x{ack.TdsVersion:X8}; the driver asked for 0x{requested:X8} ({SqlServerTls.VersionName(requested)})."
                ),
                isTransient: false,
                outcomeUnknown: false
            );
        }

        if (ack.Major < MinimumProductMajor)
        {
            throw new DatabaseConnectionException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The server is SQL Server version {ack.Major}.{ack.Minor}; the driver needs version {MinimumProductMajor} (SQL Server 2016) or later."
                ),
                isTransient: false,
                outcomeUnknown: false
            );
        }
    }

    private int KeepEnvChange(EnvChange change, int packetSize)
    {
        if (change.Unsupported)
        {
            throw new DatabaseProtocolException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The server sent an ENVCHANGE of type {change.Type} (a distributed transaction), which the driver does not support."
                )
            );
        }

        switch (change.Type)
        {
            case EnvChangeType.Routing:
                throw new DatabaseConnectionException(
                    "The server asked to route the connection to another server, which the driver does not support.",
                    isTransient: false,
                    outcomeUnknown: false
                );
            case EnvChangeType.Database:
                Database = change.NewText;
                return packetSize;
            case EnvChangeType.Language:
                Language = change.NewText;
                return packetSize;
            case EnvChangeType.Collation:
                Collation = change.NewCollation;
                return packetSize;
            case EnvChangeType.BeginTransaction:
                _transactionDescriptor = change.NewTransaction;
                return packetSize;
            case EnvChangeType.CommitTransaction:
            case EnvChangeType.RollbackTransaction:
            case EnvChangeType.TransactionEnded:
                _transactionDescriptor = 0;
                return packetSize;
            case EnvChangeType.PacketSize:
                return
                    int.TryParse(change.NewText, NumberStyles.None, CultureInfo.InvariantCulture, out int size)
                    && size is >= MinimumPacketSize and <= MaximumPacketSize
                    ? size
                    : throw new DatabaseProtocolException(
                        $"The server acknowledged a packet size outside {MinimumPacketSize} to {MaximumPacketSize} bytes (ENVCHANGE)."
                    );
            default:
                return packetSize;
        }
    }

    // spec §3.5: a session whose user options turn IMPLICIT_TRANSACTIONS or NOCOUNT on is refused.
    private async ValueTask CheckSessionAsync(CancellationToken cancellationToken)
    {
        RequestWriter.WriteSqlBatch(_writer, transactionDescriptor: 0, SessionCheckSql);
        await WriteAsync(_writer.Complete(), cancellationToken).ConfigureAwait(false);

        int? options = null;
        ErrorToken? error = null;
        _tokens.StartMessage(PacketType.TabularResult);
        while (true)
        {
            byte token = await _tokens.NextTokenAsync(long.MaxValue, cancellationToken).ConfigureAwait(false);
            if (token is TokenType.Row or TokenType.NbcRow)
            {
                ReadOnlySpan<byte> field =
                    _tokens.Columns.Count == 1
                        ? _tokens.Field(0)
                        : throw new DatabaseProtocolException("The server answered @@OPTIONS with a row that is not one column.");
                options =
                    field.Length == 4
                        ? BinaryPrimitives.ReadInt32LittleEndian(field)
                        : throw new DatabaseProtocolException("The server answered @@OPTIONS with a value that is not an int.");
            }
            else if (token == TokenType.Error)
            {
                error ??= _tokens.Message;
            }
            else if (token is TokenType.Done or TokenType.DoneProc or TokenType.DoneInProc)
            {
                if ((_tokens.Done.Status & DoneStatus.More) == 0)
                {
                    break;
                }
            }
            else if (token == TokenType.EnvChange)
            {
                KeepEnvChange(_tokens.EnvChange, PacketSize);
            }
        }

        if (error is not null)
        {
            throw ServerErrors.LoginFailure(error, _options, "The session check after login failed");
        }

        int value = options ?? throw new DatabaseProtocolException("The server answered @@OPTIONS without a row.");
        string? refused =
            (value & ImplicitTransactionsOption) != 0 ? "IMPLICIT_TRANSACTIONS"
            : (value & NoCountOption) != 0 ? "NOCOUNT"
            : null;
        if (refused is not null)
        {
            throw new DatabaseConnectionException(
                $"The server's user options turn {refused} on for new sessions, which the driver does not support. "
                    + $"Clear that bit with sp_configure 'user options'.",
                isTransient: false,
                outcomeUnknown: false
            );
        }
    }

    // Test-only hooks for the protocol probes (ProbeTests). They write caller-built messages and return every token of the
    // response as the server sent it; ENVCHANGEs among them still update the session's state.
    internal static ReadOnlyMemory<byte> AllHeadersForTest(long descriptor)
    {
        byte[] headers = new byte[RequestWriter.AllHeadersLength];
        RequestWriter.WriteAllHeaders(headers, descriptor);
        return headers;
    }

    // Frames the payload into packets of the negotiated size, the first carrying firstPacketStatus and the last
    // EndOfMessage, and reads the response.
    internal ValueTask<IReadOnlyList<ProbeToken>> SendRawForTestAsync(
        byte packetType,
        ReadOnlyMemory<byte> payload,
        byte firstPacketStatus,
        CancellationToken cancellationToken
    )
    {
        var packets = new List<(byte Type, byte Status, ReadOnlyMemory<byte> Payload)>();
        int chunk = PacketSize - TdsPacketWriter.HeaderSize;
        int offset = 0;
        do
        {
            int count = Math.Min(chunk, payload.Length - offset);
            bool last = offset + count == payload.Length;
            byte status = (byte)((offset == 0 ? firstPacketStatus : 0) | (last ? PacketStatus.EndOfMessage : 0));
            packets.Add((packetType, status, payload.Slice(offset, count)));
            offset += count;
        } while (offset < payload.Length);

        return SendPacketsForTestAsync(packets, thenAttention: false, TimeSpan.Zero, cancellationToken);
    }

    // Writes each packet with its own status (packet ids counting up from 1), then an ATTENTION when asked; reads the
    // response to its final DONE (with an attention, the DONE carrying Attention), then for `tail` more.
    internal async ValueTask<IReadOnlyList<ProbeToken>> SendPacketsForTestAsync(
        IReadOnlyList<(byte Type, byte Status, ReadOnlyMemory<byte> Payload)> packets,
        bool thenAttention,
        TimeSpan tail,
        CancellationToken cancellationToken
    )
    {
        using (var framed = new MemoryStream())
        {
            byte id = 1;
            foreach ((byte type, byte status, ReadOnlyMemory<byte> payload) in packets)
            {
                framed.Write(PacketHeader(type, status, payload.Length, id++));
                framed.Write(payload.Span);
            }

            await WriteAsync(framed.ToArray(), cancellationToken).ConfigureAwait(false);
        }

        if (thenAttention)
        {
            await WriteAsync(PacketHeader(PacketType.Attention, PacketStatus.EndOfMessage, 0, 1), cancellationToken)
                .ConfigureAwait(false);
        }

        var tokens = new List<ProbeToken>();
        bool done = false;
        while (!done)
        {
            done = await ReadProbeMessageAsync(tokens, thenAttention, cancellationToken).ConfigureAwait(false);
        }

        if (tail > TimeSpan.Zero)
        {
            await Task.Delay(tail, cancellationToken).ConfigureAwait(false);
            while (_packets.HasBufferedBytes || _socket?.Available > 0)
            {
                await ReadProbeMessageAsync(tokens, thenAttention, cancellationToken).ConfigureAwait(false);
            }
        }

        return tokens;
    }

    private static byte[] PacketHeader(byte type, byte status, int payloadLength, byte id)
    {
        int length = TdsPacketWriter.HeaderSize + payloadLength;
        return [type, status, (byte)(length >> 8), (byte)length, 0, 0, id, 0];
    }

    // Reads one response message whole and splits it into tokens with a scratch token reader over a copy, so each
    // token's bytes are kept as sent. Returns whether the message held the response's final DONE.
    private async ValueTask<bool> ReadProbeMessageAsync(
        List<ProbeToken> tokens,
        bool attention,
        CancellationToken cancellationToken
    )
    {
        const int MaxProbeBytes = 16 * 1024 * 1024;
        ReadOnlyMemory<byte> message = await _tokens
            .ReadRawMessageAsync(PacketType.TabularResult, MaxProbeBytes, cancellationToken)
            .ConfigureAwait(false);

        // A DONE after the message's own bytes tells the scratch reader's last token from the end.
        byte[] copy = new byte[message.Length + 13];
        message.CopyTo(copy);
        copy[message.Length] = TokenType.Done;
        using var stream = new MemoryStream();
        int chunk = MaximumPacketSize - TdsPacketWriter.HeaderSize;
        for (int offset = 0; offset < copy.Length; offset += chunk)
        {
            int count = Math.Min(chunk, copy.Length - offset);
            byte status = offset + count == copy.Length ? PacketStatus.EndOfMessage : (byte)0;
            stream.Write(PacketHeader(PacketType.TabularResult, status, count, 1));
            stream.Write(copy, offset, count);
        }

        stream.Position = 0;
        using var packets = new TdsPacketReader(stream, MaximumPacketSize);
        using var reader = new TokenReader(packets, _options.Limits);
        reader.StartMessage(PacketType.TabularResult);
        bool done = false;
        int first = tokens.Count;
        var starts = new List<int>();
        while (true)
        {
            byte token = await reader.NextTokenAsync(long.MaxValue, cancellationToken).ConfigureAwait(false);
            int start = (int)reader.TokenStart;
            if (start >= message.Length)
            {
                break;
            }

            starts.Add(start);
            tokens.Add(new ProbeToken(token, default));
            if (token == TokenType.EnvChange)
            {
                ApplyEnvChange(reader.EnvChange, statementIndex: 0, cause: null);
            }
            else if (token is TokenType.Done or TokenType.DoneProc or TokenType.DoneInProc)
            {
                ushort status = reader.Done.Status;
                done |= attention
                    ? (status & DoneStatus.Attention) != 0
                    : token != TokenType.DoneInProc && (status & DoneStatus.More) == 0;
            }
        }

        for (int i = 0; i < starts.Count; i++)
        {
            int end = i + 1 < starts.Count ? starts[i + 1] : message.Length;
            tokens[first + i] = tokens[first + i] with { Bytes = copy.AsMemory(starts[i], end - starts[i]).ToArray() };
        }

        return done;
    }

    // SQL Server decrypts each TLS record into a buffer of one packet and closes the connection on a record holding
    // more, so every packet goes out in a write of its own, as SqlClient writes them.
    // Writes the request _writer framed, one packet per write, each write bounded by the request's timeout and token.
    // An attention that fires while the message is being written ends it at the next packet, which goes out with
    // EndOfMessage|Ignore, so the server drops the whole message (spec §3.4); ATTENTION follows the message's end. A
    // packet write that stays blocked past Cancellation Timeout after that closes the socket. The server runs a request
    // only once its last packet arrives, so a failed write applied nothing.
    private async ValueTask WriteRequestAsync(CancellationToken cancellationToken)
    {
        await AwaitAttentionSendAsync().ConfigureAwait(false);
        ReadOnlyMemory<byte> packets = _writer.Complete();
        _reset.Written((packets.Span[1] & PacketStatus.ResetConnection) != 0);
        try
        {
            int offset = 0;
            while (offset < packets.Length)
            {
                int length = (packets.Span[offset + 2] << 8) | packets.Span[offset + 3];
                bool last = offset + length == packets.Length;
                _attention.ArmWrite(cancellationToken);
                try
                {
                    if (_attention.Fired && !last)
                    {
                        _writer.EndIgnored(offset);
                        last = true;
                    }

                    ReadOnlyMemory<byte> packet = packets.Slice(offset, length);
                    _options.WriteObserver?.Invoke(packet);
                    await _stream.WriteAsync(packet, CancellationToken.None).ConfigureAwait(false);
                    if (last)
                    {
                        await _stream.FlushAsync(CancellationToken.None).ConfigureAwait(false);
                    }
                }
                finally
                {
                    _attention.Disarm();
                }

                offset = last ? packets.Length : offset + length;
            }
        }
        catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException)
        {
            Exception? failure = _attention.Failed(e, messageCompleted: false);
            Break();
            throw failure
                ?? new DatabaseConnectionException(
                    "The connection to the server broke while sending a request.",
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

        if (_attention.TakeUnsent())
        {
            await SendAttentionAsync().ConfigureAwait(false);
        }
    }

    // An ATTENTION write still in flight goes first. A send that failed outside SendAttentionAsync's own handling
    // closes the connection here, so the write that follows fails as a broken connection.
    private async ValueTask AwaitAttentionSendAsync()
    {
        Task? send = _attention.PendingSend();
        if (send is null)
        {
            return;
        }

        await send.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (!send.IsCompletedSuccessfully)
        {
            Abort();
        }
    }

    // Sends the begun message, which carries a credential, and erases it: the buffer goes back to a shared pool.
    private async ValueTask SendCredentialAsync(CancellationToken cancellationToken)
    {
        try
        {
            await WriteAsync(_writer.Complete(), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writer.Erase();
        }
    }

    private async ValueTask WriteAsync(ReadOnlyMemory<byte> packets, CancellationToken cancellationToken)
    {
        await AwaitAttentionSendAsync().ConfigureAwait(false);
        try
        {
            while (!packets.IsEmpty)
            {
                int length = packets.Length >= TdsPacketWriter.HeaderSize ? (packets.Span[2] << 8) | packets.Span[3] : 0;
                if (length < TdsPacketWriter.HeaderSize || length > packets.Length)
                {
                    length = packets.Length;
                }

                ReadOnlyMemory<byte> packet = packets[..length];
                _options.WriteObserver?.Invoke(packet);
                await _stream.WriteAsync(packet, cancellationToken).ConfigureAwait(false);
                packets = packets[length..];
            }

            await _stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or SocketException)
        {
            // The server runs a request only once its last packet arrives, so a failed write applied nothing.
            _broken = true;
            throw new DatabaseConnectionException(
                "The connection to the server broke while sending a request.",
                isTransient: true,
                outcomeUnknown: false,
                e
            );
        }
        catch
        {
            _broken = true;
            throw;
        }
    }

    private static async Task<Socket> ConnectAsync(
        ServerAddress address,
        SqlServerSourceOptions options,
        CancellationToken cancellationToken
    )
    {
        IPEndPoint[] endpoints;
        try
        {
            endpoints = options.ResolverForTest is { } resolve
                ? await resolve(address.Host, cancellationToken).ConfigureAwait(false)
                : Array.ConvertAll(
                    await Dns.GetHostAddressesAsync(address.Host, cancellationToken).ConfigureAwait(false),
                    ip => new IPEndPoint(ip, address.Port)
                );
        }
        catch (SocketException e)
        {
            throw new DatabaseConnectionException(
                $"Could not resolve the server {address.Host}: {e.SocketErrorCode.ToString()}.",
                isTransient: true,
                outcomeUnknown: false,
                e
            );
        }

        SocketException? last = null;
        foreach (IPEndPoint endpoint in endpoints)
        {
            Socket? socket = null;
            try
            {
                socket = new Socket(endpoint.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                if (options.SocketBufferSizeForTest is int size)
                {
                    socket.SendBufferSize = size;
                    socket.ReceiveBufferSize = size;
                }

                await socket.ConnectAsync(endpoint, cancellationToken).ConfigureAwait(false);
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
            string.Create(CultureInfo.InvariantCulture, $"Could not connect to {address.Host}:{address.Port}: {reason}."),
            isTransient: true,
            outcomeUnknown: false,
            last
        );
    }
}

// One token of a probe's response: its type and its bytes as the server sent them, the type byte included.
[Experimental("DRDATA001")]
internal readonly record struct ProbeToken(byte Type, ReadOnlyMemory<byte> Bytes);

// The outcome of one of the driver's own requests: the first server error, and whether a commit ENVCHANGE arrived.
[Experimental("DRDATA001")]
// Interrupted: the timeout or cancellation an acknowledged attention ended the request with, which the caller throws
// once its follow-up rollback request has run.
internal readonly record struct DriverResult(ErrorToken? Error, bool Committed, Exception? Interrupted);
