using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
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

    private readonly PostgresSourceOptions _options;
    private readonly NetworkStream _stream;
    private readonly MessageReader _reader;
    private readonly MessageWriter _writer;
    private readonly Dictionary<string, string> _serverParameters = new(StringComparer.Ordinal);
    private int _disposed;

    private PostgresConnection(Socket socket, PostgresSourceOptions options)
    {
        _options = options;
        _stream = new NetworkStream(socket, ownsSocket: true);
        _reader = new MessageReader(_stream, options.Limits);
        _writer = new MessageWriter();
    }

    internal int ProcessId { get; private set; }

    // Null when the server sent no BackendKeyData: such a connection cannot be cancelled.
    internal byte[]? SecretKey { get; private set; }

    internal byte TransactionStatus { get; private set; }

    internal IReadOnlyDictionary<string, string> ServerParameters => _serverParameters;

    internal static async ValueTask<PostgresConnection> OpenAsync(
        PostgresSourceOptions options,
        Func<string, CancellationToken, Task<IPAddress[]>> resolver,
        CancellationToken cancellationToken
    )
    {
        if (options.SslMode != PostgresSslMode.Disable)
        {
            throw new NotSupportedException("TLS arrives in a later task; connect with SSL Mode=Disable.");
        }

        string host = options.Host!;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (options.Timeout > TimeSpan.Zero)
        {
            timeout.CancelAfter(options.Timeout);
        }

        try
        {
            Socket socket = await ConnectAsync(host, options.Port, resolver, timeout.Token).ConfigureAwait(false);
            var connection = new PostgresConnection(socket, options);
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

    public override DatabaseCommand CreateCommand(string sql) =>
        throw new NotSupportedException("Commands arrive in a later task.");

    public override DatabaseBatch CreateBatch() => throw new NotSupportedException("Batches arrive in a later task.");

    public override ValueTask<DatabaseTransaction> BeginTransactionAsync(
        IsolationLevel isolationLevel,
        CancellationToken cancellationToken = default
    ) => throw new NotSupportedException("Transactions arrive in a later task.");

    public override async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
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

    private static async Task<Socket> ConnectAsync(
        string host,
        int port,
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
        _writer.WriteStartupMessage(StartupParameters(_options));
        try
        {
            await _stream.WriteAsync(_writer.Written, cancellationToken).ConfigureAwait(false);
            await _stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (IOException e)
        {
            throw new DatabaseConnectionException(
                "The connection to the server broke while sending the startup message.",
                isTransient: true,
                outcomeUnknown: false,
                e
            );
        }
        finally
        {
            _writer.Clear();
        }

        await Authenticator
            .RunAsync(_reader, _writer, _stream, _options, overTls: false, cancellationToken)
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
                    break;
                case (byte)'E':
                    throw Authenticator.ServerError(message.ReadErrorFields(), _options);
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

        _serverParameters[parameter.Name] = parameter.Value;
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
        _stream.Dispose();
        _reader.Dispose();
        _writer.Dispose();
    }
}
