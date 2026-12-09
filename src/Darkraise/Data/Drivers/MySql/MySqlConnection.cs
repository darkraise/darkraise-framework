using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Darkraise.Data.Drivers.MySql.Authentication;
using Darkraise.Data.Drivers.MySql.Protocol;

namespace Darkraise.Data.Drivers.MySql;

// One MySQL session: the socket, the packet reader and writer, and what the handshake and the session setup reported
// (spec §3.2).
[Experimental("DRDATA001")]
internal sealed class MySqlConnection : DatabaseConnection
{
    private const byte ComQuit = 0x01;
    private const byte ComQuery = 0x03;

    private readonly MySqlSourceOptions _options;
    private readonly Stream _stream;
    private readonly PacketReader _reader;
    private readonly PacketWriter _writer = new();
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
    internal ushort StatusFlags { get; private set; }

    // The session setup's values: the first and third are global settings the server reported at setup.
    internal bool RollbackOnTimeout { get; private set; }

    internal long MaxAllowedPacket { get; private set; }

    internal bool ActivateAllRolesOnLogin { get; private set; }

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

    public override DatabaseCommand CreateCommand(string sql) =>
        throw new NotSupportedException("MySQL commands are not implemented yet.");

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

    internal async ValueTask SendWrittenAsync(CancellationToken cancellationToken)
    {
        await SendAsync(_writer.Written, cancellationToken).ConfigureAwait(false);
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
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (_broken)
        {
            throw new DatabaseConnectionException("The connection is broken.", isTransient: false, outcomeUnknown: false);
        }

        try
        {
            _writer.Clear();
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
