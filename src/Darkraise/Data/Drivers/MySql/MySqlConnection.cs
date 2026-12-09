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
    private const byte ComQuery = 0x03;
    private const byte ComStmtPrepare = 0x16;
    private const byte ComStmtClose = 0x19;

    private readonly MySqlSourceOptions _options;
    private readonly Stream _stream;
    private readonly PacketReader _reader;
    private readonly PacketWriter _writer = new();
    private readonly List<uint> _pendingCloses = [];
    private MySqlRowReader? _openReader;
    private int _disposed;
    private bool _broken;

    private MySqlConnection(Stream stream, MySqlSourceOptions options)
    {
        _options = options;
        _stream = stream;
        _reader = new PacketReader(stream, options.Limits);
    }

    internal MySqlSourceOptions Options => _options;

    internal bool IsBroken => _broken;

    internal string ServerVersion { get; private set; } = "";

    internal uint ConnectionId { get; private set; }

    // The flags the handshake response sent.
    internal uint ClientFlags { get; private set; }

    // The status flags of the last OK packet read.
    internal ushort StatusFlags { get; set; }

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
        if (options.SslMode != MySqlSslMode.None)
        {
            throw new NotSupportedException("TLS is not implemented yet: set SslMode=None.");
        }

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
        return answer.Error is { } error
            ? throw ServerErrors.ToException(error, _options, statementIndex: null)
            : answer.AffectedRows;
    }

    // One driver statement over COM_QUERY, its rows' fields as text (null for NULL).
    internal async ValueTask<List<string?[]>> QueryTextAsync(string sql, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sql);
        var rows = new List<string?[]>();
        Answer answer = await QueryAsync(sql, rows, cancellationToken).ConfigureAwait(false);
        return answer.Error is { } error ? throw ServerErrors.ToException(error, _options, statementIndex: null) : rows;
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

    // Runs one caller statement and returns the reader of its answer, whose first result header is read: prepared,
    // executed with its parameters in binary and closed (the COM_STMT_CLOSE leads the next write). Under
    // ForceTextProtocolForTest a statement without parameters goes through COM_QUERY instead.
    internal async ValueTask<MySqlRowReader> ExecuteAsync(
        string sql,
        MySqlParameterWriter parameters,
        CancellationToken cancellationToken
    )
    {
        CheckIdle();
        byte[] text = TextCodecs.Encode(sql, "The statement");
        bool binary = !_options.ForceTextProtocolForTest;
        if (!binary && parameters.Count > 0)
        {
            throw new NotSupportedException("The text protocol carries no parameters; this statement has some.");
        }

        try
        {
            _writer.Clear();
            WritePendingCloses();
            _writer.BeginCommand();
            _writer.BeginPacket();
            _writer.WriteByte(binary ? ComStmtPrepare : ComQuery);
            _writer.WriteBytes(text);
            _writer.EndPacket();
            await SendWrittenAsync(cancellationToken).ConfigureAwait(false);
            if (binary)
            {
                uint statement = await ReadPrepareAnswerAsync(parameters.Count, cancellationToken).ConfigureAwait(false);
                _writer.BeginCommand();
                _writer.BeginPacket();
                parameters.WriteExecute(_writer, statement);
                _writer.EndPacket();
                await SendWrittenAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (e is DatabaseConnectionException or DatabaseProtocolException or OperationCanceledException)
        {
            _broken = true;
            throw;
        }

        var reader = new MySqlRowReader(this, binary);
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

            StatusFlags = ok.StatusFlags;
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
    // which leaves the connection idle. The statement is queued for closing as soon as its id is known.
    private async ValueTask<uint> ReadPrepareAnswerAsync(int parameterCount, CancellationToken cancellationToken)
    {
        ReadOnlyMemory<byte> first = await _reader.ReadAsync(PacketKind.PrepareOk, cancellationToken).ConfigureAwait(false);
        ReadOnlySpan<byte> answer = first.Span;
        if (!answer.IsEmpty && answer[0] == PacketHeaders.Err)
        {
            throw ServerErrors.ToException(ErrPacket.Parse(answer), _options, statementIndex: null);
        }

        if (answer.Length < 12 || answer[0] != PacketHeaders.Ok)
        {
            throw PacketReader.Malformed(PacketKind.PrepareOk, "it is not a COM_STMT_PREPARE_OK");
        }

        uint statement = BinaryPrimitives.ReadUInt32LittleEndian(answer[1..]);
        int columns = BinaryPrimitives.ReadUInt16LittleEndian(answer[5..]);
        int parameters = BinaryPrimitives.ReadUInt16LittleEndian(answer[7..]);
        _pendingCloses.Add(statement);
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

        if (parameters != parameterCount)
        {
            throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The statement has {parameters} parameter placeholders, but {parameterCount} parameters were added."
                )
            );
        }

        return statement;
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
                throw ServerErrors.ToException(ErrPacket.Parse(row.Span), _options, statementIndex: null);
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
        ClientFlags = Handshake.ClientFlags(_options);

        var flow = new AuthenticationFlow(_options, isSecure: false, SendAsync);
        byte[] authData = flow.Begin(handshake.Plugin, handshake.PluginData);
        _writer.Clear();
        _writer.SequenceId = _reader.SequenceId;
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
                isTransient: false,
                outcomeUnknown: true,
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
}
