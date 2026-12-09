using System.Buffers.Binary;
using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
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
    private const byte ComInitDb = 0x02;
    private const byte ComQuery = 0x03;
    private const byte ComResetConnection = 0x1F;
    private const byte ComStmtPrepare = 0x16;
    private const byte ComStmtClose = 0x19;

    // ER_UNKNOWN_STMT_HANDLER, ER_NEED_REPREPARE, ER_MAX_PREPARED_STMT_COUNT_REACHED, ER_UNSUPPORTED_PS.
    private const int UnknownStatementHandler = 1243;
    private const int NeedReprepare = 1615;
    private const int PreparedStatementCap = 1461;
    private const int UnsupportedPreparedStatement = 1295;

    private readonly MySqlSourceOptions _options;
    private Stream _stream;
    private readonly PacketReader _reader;
    private readonly PacketWriter _writer = new();
    private readonly List<uint> _pendingCloses = [];
    private MySqlRowReader? _openReader;
    private int _disposed;
    private bool _broken;
    private bool _resetForTest;

    private MySqlConnection(Stream stream, MySqlSourceOptions options)
    {
        _options = options;
        _stream = stream;
        _reader = new PacketReader(stream, options.Limits);
        Statements = new PreparedStatements(options.MaxAutoPrepare);
    }

    internal MySqlSourceOptions Options => _options;

    internal bool IsBroken => _broken;

    internal PreparedStatements Statements { get; }

    // An explicit transaction the driver opened is in progress; the server's SERVER_STATUS_IN_TRANS is not this flag,
    // since the driver's own batch wrap sets that too.
    internal bool InTransaction { get; set; }

    internal string ServerVersion { get; private set; } = "";

    internal bool UsesTls { get; private set; }

    internal uint ConnectionId { get; private set; }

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

    // A connection over a stream already past the session setup, for tests.
    internal static MySqlConnection ForStream(Stream stream, MySqlSourceOptions options) => new(stream, options);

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
            Socket socket = await ConnectAsync(server, options.Port, resolver, timeout.Token).ConfigureAwait(false);
            var connection = new MySqlConnection(new NetworkStream(socket, ownsSocket: true), options);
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

    public override DatabaseBatch CreateBatch() => throw new NotSupportedException("MySQL batches are not implemented yet.");

    public override ValueTask<DatabaseTransaction> BeginTransactionAsync(
        IsolationLevel isolationLevel,
        CancellationToken cancellationToken = default
    ) => throw new NotSupportedException("MySQL transactions are not implemented yet.");

    // One driver statement over COM_QUERY; rows are read and dropped, and the affected counts summed.
    internal override async ValueTask<long> ExecuteScriptAsync(string sql, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sql);
        Answer answer = await QueryAsync(sql, rows: null, cancellationToken).ConfigureAwait(false);
        return answer.Error is { } error ? throw ServerError(error, statementIndex: null) : answer.AffectedRows;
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

    // Runs one caller statement and returns the reader of its answer, whose first result header is read: prepared
    // once and cached (spec §3.4), executed with its parameters in binary; a statement the server refuses to prepare
    // runs through COM_QUERY. Outside an explicit transaction a statement the server lost (1243) or wants re-prepared
    // (1615) is prepared and run once more, since its answer began with the error and nothing reached the caller.
    // Under ForceTextProtocolForTest a statement without parameters goes through COM_QUERY instead.
    internal async ValueTask<MySqlRowReader> ExecuteAsync(
        string sql,
        MySqlParameterWriter parameters,
        CancellationToken cancellationToken
    )
    {
        CheckIdle();
        DriverLog.Executing(_options, sql, parameters);
        if (_options.ForceTextProtocolForTest)
        {
            if (parameters.Count > 0)
            {
                throw new NotSupportedException("The text protocol carries no parameters; this statement has some.");
            }

            return await QueryReaderAsync(sql, cancellationToken).ConfigureAwait(false);
        }

        for (bool rerun = false; ; rerun = true)
        {
            PreparedStatements.Entry statement = await PrepareAsync(sql, parameters.Count, cancellationToken)
                .ConfigureAwait(false);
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
                _writer.Clear();
                WritePendingCloses();
                _writer.BeginCommand();
                _writer.BeginPacket();
                parameters.WriteExecute(_writer, statement.StatementId);
                _writer.EndPacket();
                await SendWrittenAsync(cancellationToken).ConfigureAwait(false);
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
            catch (DatabaseServerException e) when (e.ErrorNumber is UnknownStatementHandler or NeedReprepare)
            {
                Statements.Remove(statement, close: e.ErrorNumber == NeedReprepare && statement.IsCached, _pendingCloses);
                if (rerun || InTransaction)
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

    // A server error on a command that was written; an error that ends the session (1053, 4031) breaks the connection.
    internal DatabaseServerException ServerError(ErrPacket error, int? statementIndex)
    {
        if (ServerErrors.EndsSession(error.ErrorNumber))
        {
            _broken = true;
        }

        return ServerErrors.ToException(error, _options, statementIndex);
    }

    internal void Observe(OkPacket ok)
    {
        StatusFlags = ok.StatusFlags;
        if (ok.SessionState.Count > 0)
        {
            LastSessionState.AddRange(ok.SessionState);
        }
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
            Observe(ok);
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

    // Sends the pending write; the answer's first packet carries the id after the write's last packet.
    internal async ValueTask SendWrittenAsync(CancellationToken cancellationToken)
    {
        await SendAsync(_writer.Written, cancellationToken).ConfigureAwait(false);
        _reader.SequenceId = _writer.SequenceId;
        _writer.Clear();
    }

    // Reads one command's answer, every result of it: an OK, an ERR, or result sets whose rows are kept as text when
    // rows is not null.
    internal async ValueTask<Answer> ReadAnswerAsync(List<string?[]>? rows, CancellationToken cancellationToken)
    {
        _reader.SequenceId = 1;
        long affected = 0;
        while (true)
        {
            ReadOnlyMemory<byte> header = await _reader
                .ReadAsync(PacketKind.ResultSetHeader, cancellationToken)
                .ConfigureAwait(false);
            OkPacket ok;
            switch (PacketReader.ReadResultSetHeader(header.Span, _options.Limits, out int columns))
            {
                case ResultSetHeader.Error:
                    return new Answer(ErrPacket.Parse(header.Span), affected);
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
                    ok = await ReadRowsAsync(columns, rows, cancellationToken).ConfigureAwait(false);
                    break;
            }

            Observe(ok);
            if ((ok.StatusFlags & ServerStatus.MoreResultsExist) == 0)
            {
                return new Answer(null, affected);
            }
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
        DriverLog.Executing(_options, sql, parameters: null);
        try
        {
            _writer.Clear();
            WritePendingCloses();
            WriteQuery(sql);
            await SendWrittenAsync(cancellationToken).ConfigureAwait(false);
            return await ReadAnswerAsync(rows, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (e is DatabaseConnectionException or DatabaseProtocolException or OperationCanceledException)
        {
            _broken = true;
            throw;
        }
    }

    private void CheckIdle()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (_broken)
        {
            throw new DatabaseConnectionException("The connection is broken.", isTransient: false, outcomeUnknown: false);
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
                _writer.Clear();
                WritePendingCloses();
                int resetAnswers = WriteResetForTest();
                _writer.BeginCommand();
                _writer.BeginPacket();
                _writer.WriteByte(ComStmtPrepare);
                _writer.WriteBytes(text);
                _writer.EndPacket();
                await SendWrittenAsync(cancellationToken).ConfigureAwait(false);
                for (int i = 0; i < resetAnswers; i++)
                {
                    await ReadAnswerAsync(null, cancellationToken).ConfigureAwait(false);
                }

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

    // One statement over COM_QUERY, its rows read as text.
    private async ValueTask<MySqlRowReader> QueryReaderAsync(string sql, CancellationToken cancellationToken)
    {
        byte[] text = TextCodecs.Encode(sql, "The statement");
        try
        {
            _writer.Clear();
            WritePendingCloses();
            _writer.BeginCommand();
            _writer.BeginPacket();
            _writer.WriteByte(ComQuery);
            _writer.WriteBytes(text);
            _writer.EndPacket();
            await SendWrittenAsync(cancellationToken).ConfigureAwait(false);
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

    // Test use only (PrependResetForTest): the reset frees every prepared statement, so the cache and the closes left
    // to send are dropped, and the next prepare's write is led by the reset.
    internal void PrependResetForTest()
    {
        Statements.Clear();
        _pendingCloses.Clear();
        _resetForTest = true;
    }

    // The per-rent reset of spec §3.5's fallback, when PrependResetForTest asked for it; returns the answers it adds.
    private int WriteResetForTest()
    {
        if (!_resetForTest)
        {
            return 0;
        }

        _resetForTest = false;
        _writer.BeginCommand();
        _writer.BeginPacket();
        _writer.WriteByte(ComResetConnection);
        _writer.EndPacket();
        WriteQuery(SessionSetup.Names);
        WriteQuery(SessionSetup.Settings);
        int answers = 3;
        if (!string.IsNullOrEmpty(_options.Database))
        {
            _writer.BeginCommand();
            _writer.BeginPacket();
            _writer.WriteByte(ComInitDb);
            _writer.WriteBytes(Encoding.UTF8.GetBytes(_options.Database));
            _writer.EndPacket();
            answers++;
        }

        WriteQuery("SET ROLE DEFAULT");
        return answers + 1;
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
        ReadOnlyMemory<byte> first = await _reader.ReadAsync(PacketKind.PrepareOk, cancellationToken).ConfigureAwait(false);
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
            await _reader.ReadAsync(PacketKind.ColumnDefinition, cancellationToken).ConfigureAwait(false);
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

    private static bool Breaks(Exception e) =>
        e is OperationCanceledException || (e is DatabaseException && e is not DatabaseServerException);

    // Under CLIENT_DEPRECATE_EOF: the column definitions, then the rows up to the OK packet ending them.
    private async ValueTask<OkPacket> ReadRowsAsync(int columns, List<string?[]>? rows, CancellationToken cancellationToken)
    {
        for (int i = 0; i < columns; i++)
        {
            await _reader.ReadAsync(PacketKind.ColumnDefinition, cancellationToken).ConfigureAwait(false);
        }

        while (true)
        {
            ReadOnlyMemory<byte> row = await _reader.ReadAsync(PacketKind.Row, cancellationToken).ConfigureAwait(false);
            if (PacketReader.IsEndOfRows(row.Span))
            {
                return OkPacket.Parse(row.Span);
            }

            if (!row.IsEmpty && row.Span[0] == PacketHeaders.Err)
            {
                throw ServerError(ErrPacket.Parse(row.Span), statementIndex: null);
            }

            string?[]? values = rows is null ? null : new string?[columns];
            int position = 0;
            for (int i = 0; i < columns; i++)
            {
                if (
                    PacketReader.ReadField(row.Span, ref position, _options.Limits, PacketKind.Row, out int start, out int length)
                    && values is not null
                )
                {
                    values[i] = Encoding.UTF8.GetString(row.Span.Slice(start, length));
                }
            }

            if (position != row.Length)
            {
                throw PacketReader.Malformed(PacketKind.Row, "bytes follow its last field");
            }

            if (values is not null)
            {
                rows!.Add(values);
            }
        }
    }

    private async Task StartAsync(CancellationToken cancellationToken)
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
        }

        var flow = new AuthenticationFlow(_options, isSecure: overTls, SendAsync);
        byte[] authData = flow.Begin(handshake.Plugin, handshake.PluginData);
        handshake.WriteResponse(_writer, _options, ClientFlags, authData);
        await SendAsync(_writer.Written, cancellationToken).ConfigureAwait(false);
        _reader.SequenceId = _writer.SequenceId;
        _writer.Clear();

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
        _stream.Dispose();
        _reader.Dispose();
        _writer.Dispose();
    }

    // One command's answer: the server's ERR, or null and the affected counts of its results.
    internal readonly record struct Answer(ErrPacket? Error, long AffectedRows);

    // A prepare's answer: the server's ERR, or null with the statement's id and parameter count.
    private readonly record struct PrepareAnswer(ErrPacket? Error, uint StatementId, int ParameterCount);
}
