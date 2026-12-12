using System.Buffers.Binary;
using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Darkraise.Data.Drivers.SqlServer.Protocol;

namespace Darkraise.Data.Drivers.SqlServer;

// One TDS session (spec §3.2): TCP, pre-login, TLS inside pre-login packets, LOGIN7, then the session check. No login
// leaves without TLS: under Optional a server answering ENCRYPT_OFF gets a TLS handshake for LOGIN7 alone.
[Experimental("DRDATA001")]
internal sealed class SqlServerConnection : DatabaseConnection
{
    private const int MinimumProductMajor = 13;
    private const int MinimumPacketSize = 512;
    private const int MaximumPacketSize = 32768;
    private const string SessionCheckSql = "SELECT @@OPTIONS";
    private const int ImplicitTransactionsOption = 2;
    private const int NoCountOption = 512;
    private const SslProtocols FramedTlsProtocols = SslProtocols.Tls12;

    private readonly SqlServerSourceOptions _options;
    private readonly Socket _socket;
    private readonly NetworkStream _network;
    private readonly TdsPacketWriter _writer;
    private readonly TdsPacketReader _packets;
    private readonly TokenReader _tokens;
    private SslStream? _tls;
    private Stream _stream;
    private int _disposed;
    private volatile bool _broken;

    private SqlServerConnection(Socket socket, SqlServerSourceOptions options)
    {
        _options = options;
        _socket = socket;
        _network = new NetworkStream(socket, ownsSocket: true);
        _stream = _network;
        _writer = new TdsPacketWriter(TlsPreLoginStream.HandshakePacketSize);
        _packets = new TdsPacketReader(_network, TlsPreLoginStream.HandshakePacketSize);
        _tokens = new TokenReader(_packets, options.Limits);
    }

    internal LoginAck LoginAck { get; private set; }

    internal string? Database { get; private set; }

    internal string? Language { get; private set; }

    internal Collation? Collation { get; private set; }

    internal int PacketSize => _writer.PacketSize;

    // True once TLS protects the whole session; false under login-only encryption.
    internal bool EncryptsSession { get; private set; }

    internal IPEndPoint? RemoteEndPoint => _socket.RemoteEndPoint as IPEndPoint;

    internal override bool IsBroken => _broken || Volatile.Read(ref _disposed) != 0;

    internal static async ValueTask<SqlServerConnection> OpenAsync(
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

    public override DatabaseCommand CreateCommand(string sql) => throw new NotSupportedException();

    public override DatabaseBatch CreateBatch() => throw new NotSupportedException();

    public override ValueTask<DatabaseTransaction> BeginTransactionAsync(
        IsolationLevel isolationLevel,
        CancellationToken cancellationToken = default
    ) => throw new NotSupportedException();

    internal override ValueTask<long> ExecuteScriptAsync(string sql, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public override ValueTask DisposeAsync()
    {
        Close();
        return ValueTask.CompletedTask;
    }

    internal void Close()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _tls?.Dispose();
        _network.Dispose();
        _tokens.Dispose();
        _packets.Dispose();
        _writer.Dispose();
    }

    private async ValueTask StartAsync(ServerAddress address, CancellationToken cancellationToken)
    {
        if (_options.Encrypt == SqlServerEncrypt.Strict)
        {
            throw new DatabaseConnectionException(
                "Encrypt=Strict is not supported by this build of the driver; use Encrypt=Mandatory.",
                isTransient: false,
                outcomeUnknown: false
            );
        }

        PreLoginAnswer answer = await PreLoginAsync(address, cancellationToken).ConfigureAwait(false);
        bool loginOnly = Encryption(answer.Encryption!.Value, address);
        await StartTlsAsync(address, cancellationToken).ConfigureAwait(false);
        EncryptsSession = !loginOnly;

        _writer.Begin(PacketType.Login7);
        Login7.Write(_writer, LoginRequest(address), []);
        await WriteAsync(_writer.Complete(), cancellationToken).ConfigureAwait(false);
        if (loginOnly)
        {
            // TDS login-only encryption: the rest of the session runs in plaintext on the socket.
            _stream = _network;
            _packets.UseStream(_network);
        }

        int packetSize = await ReadLoginAsync(cancellationToken).ConfigureAwait(false);
        _writer.PacketSize = packetSize;
        _packets.PacketSize = packetSize;
        await CheckSessionAsync(cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask<PreLoginAnswer> PreLoginAsync(ServerAddress address, CancellationToken cancellationToken)
    {
        EncryptionOption offer = _options.Encrypt == SqlServerEncrypt.Mandatory ? EncryptionOption.On : EncryptionOption.Off;
        _writer.Begin(PacketType.PreLogin);
        PreLoginMessage.Write(_writer, offer, address.Instance ?? "", 0, Guid.NewGuid(), Guid.NewGuid());
        await WriteAsync(_writer.Complete(), cancellationToken).ConfigureAwait(false);
        ReadOnlyMemory<byte> message = await _packets
            .ReadMessageAsync(PacketType.TabularResult, TlsPreLoginStream.HandshakePacketSize, long.MaxValue, cancellationToken)
            .ConfigureAwait(false);
        PreLoginAnswer answer = PreLoginMessage.Parse(message.Span, strict: false);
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

    // Whether only LOGIN7 is encrypted; throws when the answer leaves the login without TLS or breaks the mode.
    private bool Encryption(EncryptionOption answer, ServerAddress address)
    {
        if (answer is EncryptionOption.On or EncryptionOption.Required)
        {
            return false;
        }

        if (answer == EncryptionOption.Off && _options.Encrypt == SqlServerEncrypt.Optional)
        {
            return true;
        }

        string why =
            answer == EncryptionOption.NotSupported
                ? "does not support encryption, and the driver never sends a login without TLS"
                : "answered that it will not encrypt the session";
        throw new DatabaseConnectionException(
            string.Create(
                CultureInfo.InvariantCulture,
                $"The server at {address.Host}:{address.Port} {why}, which Encrypt={_options.Encrypt.ToString()} refuses."
            ),
            isTransient: false,
            outcomeUnknown: false
        );
    }

    private async ValueTask StartTlsAsync(ServerAddress address, CancellationToken cancellationToken)
    {
        var framing = new TlsPreLoginStream(_network);
        X509Certificate2Collection? roots = _options.TrustServerCertificate
            ? null
            : CertificateValidation.LoadRoots(_options.RootCertificate, "Root Certificate");
        SslPolicyErrors rejected = SslPolicyErrors.None;
        bool wasRejected = false;
        var authentication = new SslClientAuthenticationOptions
        {
            TargetHost = _options.HostNameInCertificate ?? address.Host,
            EnabledSslProtocols = _options.TlsProtocolsForTest ?? FramedTlsProtocols,
            CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
            RemoteCertificateValidationCallback = (_, _, _, errors) =>
            {
                if (_options.TrustServerCertificate || CertificateValidation.Validate(errors, checkHostName: true, out _))
                {
                    return true;
                }

                rejected = errors;
                wasRejected = true;
                return false;
            },
        };
        if (roots is not null)
        {
            authentication.CertificateChainPolicy = CertificateValidation.ChainPolicy(roots);
        }

        // The network stream outlives the TLS stream under login-only encryption, so Close disposes both.
        var tls = new SslStream(framing, leaveInnerStreamOpen: true);
        try
        {
            await tls.AuthenticateAsClientAsync(authentication, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            await tls.DisposeAsync().ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (wasRejected)
            {
                throw new DatabaseConnectionException(
                    $"The server's certificate failed validation: {rejected.ToString()}. Set Root Certificate to the PEM file "
                        + "of the CA that issued it, or TrustServerCertificate=true to accept it without validation. "
                        + "SqlClient's Encrypt=Optional does not validate the certificate; this driver validates it under "
                        + "every mode, so the self-signed certificate of a stock server fails here.",
                    isTransient: false,
                    outcomeUnknown: false,
                    e
                );
            }

            if (e is DatabaseProtocolException)
            {
                throw;
            }

            if (e is AuthenticationException)
            {
                throw new DatabaseConnectionException(
                    "The TLS handshake with the server failed.",
                    isTransient: false,
                    outcomeUnknown: false,
                    e
                );
            }

            if (e is IOException { InnerException: DatabaseProtocolException protocol })
            {
                throw new DatabaseConnectionException(protocol.Message, isTransient: false, outcomeUnknown: false, e);
            }

            if (e is IOException)
            {
                throw new DatabaseConnectionException(
                    "The connection to the server broke during the TLS handshake.",
                    isTransient: true,
                    outcomeUnknown: false,
                    e
                );
            }

            throw;
        }
        finally
        {
            CertificateValidation.DisposeRoots(roots);
        }

        framing.Framing = false;
        _tls = tls;
        _stream = tls;
        _packets.UseStream(tls);
    }

    private Login7Request LoginRequest(ServerAddress address) =>
        new(
            Login7.TdsVersion74,
            _options.PacketSize,
            _options.WorkstationId ?? "",
            _options.UserId ?? "",
            _options.Password ?? "",
            _options.ApplicationName ?? "",
            address.Host,
            _options.CurrentLanguage ?? "",
            _options.InitialCatalog ?? "",
            IntegratedSecurity: false
        );

    // Reads the login's answer to its final DONE; returns the packet size the server acknowledged.
    private async ValueTask<int> ReadLoginAsync(CancellationToken cancellationToken)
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
                    CheckLoginAck(_tokens.LoginAck);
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
                        DatabaseServerException inner = ServerErrors.ToException(error, _options, statementIndex: null);
                        throw new DatabaseConnectionException(
                            "The server refused the login: " + inner.Message,
                            isTransient: false,
                            outcomeUnknown: false,
                            inner
                        );
                    }

                    return acknowledged
                        ? packetSize
                        : throw new DatabaseProtocolException("The server ended the login without a LOGINACK.");
                case TokenType.Info:
                case TokenType.FeatureExtAck:
                    break;
                default:
                    throw new DatabaseProtocolException(
                        $"The server sent a {TokenType.Name(token)} token in its answer to the login."
                    );
            }
        }
    }

    private static void CheckLoginAck(LoginAck ack)
    {
        if (ack.TdsVersion != Login7.TdsVersion74)
        {
            throw new DatabaseConnectionException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The server answered with TDS version 0x{ack.TdsVersion:X8}; the driver asked for 0x{Login7.TdsVersion74:X8} (TDS 7.4)."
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
        _writer.Begin(PacketType.SqlBatch);
        WriteAllHeaders(_writer, transactionDescriptor: 0);
        WriteUtf16(_writer, SessionCheckSql);
        await WriteAsync(_writer.Complete(), cancellationToken).ConfigureAwait(false);

        int? options = null;
        ErrorToken? error = null;
        _tokens.StartMessage(PacketType.TabularResult);
        while (true)
        {
            byte token = await _tokens.NextTokenAsync(long.MaxValue, cancellationToken).ConfigureAwait(false);
            if (token is TokenType.Row or TokenType.NbcRow)
            {
                ReadOnlySpan<byte> field = _tokens.Field(0);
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
            DatabaseServerException inner = ServerErrors.ToException(error, _options, statementIndex: null);
            throw new DatabaseConnectionException(
                "The session check after login failed: " + inner.Message,
                isTransient: false,
                outcomeUnknown: false,
                inner
            );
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

    // ALL_HEADERS (MS-TDS 2.2.5.3) with the transaction descriptor header alone, as every SQL batch and RPC carries.
    internal static void WriteAllHeaders(TdsPacketWriter writer, long transactionDescriptor)
    {
        Span<byte> headers = stackalloc byte[22];
        BinaryPrimitives.WriteInt32LittleEndian(headers, 22);
        BinaryPrimitives.WriteInt32LittleEndian(headers[4..], 18);
        BinaryPrimitives.WriteUInt16LittleEndian(headers[8..], 2);
        BinaryPrimitives.WriteInt64LittleEndian(headers[10..], transactionDescriptor);
        BinaryPrimitives.WriteInt32LittleEndian(headers[18..], 1);
        writer.Write(headers);
    }

    private static void WriteUtf16(TdsPacketWriter writer, string text)
    {
        byte[] bytes = Encoding.Unicode.GetBytes(text);
        writer.Write(bytes);
    }

    private async ValueTask WriteAsync(ReadOnlyMemory<byte> packets, CancellationToken cancellationToken)
    {
        _options.WriteObserver?.Invoke(packets);
        try
        {
            await _stream.WriteAsync(packets, cancellationToken).ConfigureAwait(false);
            await _stream.FlushAsync(cancellationToken).ConfigureAwait(false);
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
