using System.Buffers.Binary;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Darkraise.Data.Drivers.SqlServer.Protocol;

namespace Darkraise.Tests.Data.Drivers.SqlServer;

internal sealed record SqlServerScriptedServerOptions
{
    // Sets both socket buffers of every accepted connection (and the listener's receive buffer).
    public int? SocketBufferSize { get; init; }

    // Accepts connections and never reads from them: the client's first read waits until its own timeout.
    public bool NeverRead { get; init; }
}

// One message the client sent: its type, the status of its first packet and its payload.
internal readonly record struct ScriptedMessage(byte Type, byte Status, ReadOnlyMemory<byte> Payload);

// A loopback SQL Server that runs a script for every connection it accepts.
internal sealed class SqlServerScriptedServer : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly Func<SqlServerScriptedSession, CancellationToken, Task> _script;
    private readonly SqlServerScriptedServerOptions _options;
    private readonly CancellationTokenSource _stop = new();
    private readonly List<SqlServerScriptedSession> _sessions = [];
    private readonly List<Socket> _idle = [];
    private readonly List<Task> _scripts = [];
    private readonly Task _accepting;

    private SqlServerScriptedServer(
        Func<SqlServerScriptedSession, CancellationToken, Task> script,
        SqlServerScriptedServerOptions options
    )
    {
        _script = script;
        _options = options;
        _listener = new TcpListener(IPAddress.Loopback, 0);
        if (options.SocketBufferSize is int size)
        {
            _listener.Server.ReceiveBufferSize = size;
        }

        _listener.Start();
        _accepting = AcceptAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public IReadOnlyList<SqlServerScriptedSession> Sessions
    {
        get
        {
            lock (_sessions)
            {
                return [.. _sessions];
            }
        }
    }

    // The PEM file of the self-signed certificate every session presents, for Root Certificate.
    public static string RootPath => TestCertificate.Value.RootPath;

    internal static X509Certificate2 Certificate => TestCertificate.Value.Certificate;

    private static Lazy<(X509Certificate2 Certificate, string RootPath)> TestCertificate { get; } = new(CreateCertificate);

    public static Task<SqlServerScriptedServer> StartAsync(
        Func<SqlServerScriptedSession, CancellationToken, Task> script,
        SqlServerScriptedServerOptions? options = null
    ) => Task.FromResult(new SqlServerScriptedServer(script, options ?? new SqlServerScriptedServerOptions()));

    // Waits for every script started so far; a script's failure is rethrown here.
    public Task WhenScriptsCompleteAsync()
    {
        lock (_sessions)
        {
            return Task.WhenAll(_scripts);
        }
    }

    // Rethrows a script's failure; an ending the disposal or the client's departure causes is not one.
    public async ValueTask DisposeAsync()
    {
        try
        {
            await _stop.CancelAsync();
            _listener.Stop();
            await _accepting;
            foreach (SqlServerScriptedSession session in Sessions)
            {
                session.Dispose();
            }

            lock (_idle)
            {
                foreach (Socket socket in _idle)
                {
                    socket.Dispose();
                }
            }

            Task scripts = WhenScriptsCompleteAsync();
            await scripts.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            Exception? failure = scripts.Exception?.InnerExceptions.FirstOrDefault(e => !IsStopped(e));
            if (failure is not null)
            {
                ExceptionDispatchInfo.Throw(failure);
            }
        }
        finally
        {
            _stop.Dispose();
        }
    }

    private static bool IsStopped(Exception e) =>
        e is OperationCanceledException or ObjectDisposedException or IOException or SocketException or AuthenticationException;

    private async Task AcceptAsync()
    {
        while (true)
        {
            Socket socket;
            try
            {
                socket = await _listener.AcceptSocketAsync(_stop.Token);
            }
            catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException)
            {
                return;
            }
            // A listener stopped between two accepts refuses the next one as not listening before it looks at the token.
            catch (InvalidOperationException) when (_stop.IsCancellationRequested)
            {
                return;
            }

            if (_options.SocketBufferSize is int size)
            {
                socket.ReceiveBufferSize = size;
                socket.SendBufferSize = size;
            }

            if (_options.NeverRead)
            {
                lock (_idle)
                {
                    _idle.Add(socket);
                }

                continue;
            }

            var session = new SqlServerScriptedSession(socket);
            lock (_sessions)
            {
                _sessions.Add(session);
                _scripts.Add(Task.Run(() => _script(session, _stop.Token)));
            }
        }
    }

    private static (X509Certificate2, string) CreateCertificate()
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=Darkraise scripted SQL Server", key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], critical: false));
        using X509Certificate2 created = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddMinutes(-5),
            DateTimeOffset.UtcNow.AddDays(1)
        );
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-sqlserver-root-{Guid.NewGuid():N}.pem");
        File.WriteAllText(path, created.ExportCertificatePem());
        AppDomain.CurrentDomain.ProcessExit += (_, _) => File.Delete(path);
        // Windows' TLS stack needs a key it can find again, which an ephemeral key is not.
        return (X509CertificateLoader.LoadPkcs12(created.Export(X509ContentType.Pfx), null), path);
    }
}

// One accepted connection. Messages are read and written as TDS packets on the current stream: the socket, or TLS once
// StartTlsAsync ran.
internal sealed class SqlServerScriptedSession : IDisposable
{
    // @@OPTIONS of a session logged in with fODBC: ANSI_WARNINGS, ANSI_PADDING, ANSI_NULLS, ARITHABORT,
    // QUOTED_IDENTIFIER, ANSI_NULL_DFLT_ON and CONCAT_NULL_YIELDS_NULL.
    public const int DefaultOptions = 5176;

    private readonly Socket _socket;
    private readonly NetworkStream _network;
    private readonly List<ScriptedMessage> _received = [];
    private Stream _stream;
    private byte _packetId;

    internal SqlServerScriptedSession(Socket socket)
    {
        _socket = socket;
        _network = new NetworkStream(socket, ownsSocket: true);
        _stream = _network;
    }

    public IReadOnlyList<ScriptedMessage> Received
    {
        get
        {
            lock (_received)
            {
                return [.. _received];
            }
        }
    }

    public int PacketSize { get; set; } = 4096;

    // The LOGIN7 payload AcceptLoginAsync or AcceptStrictLoginAsync read.
    public ReadOnlyMemory<byte> Login { get; private set; }

    // The TLS version and ALPN protocol the last handshake negotiated.
    public SslProtocols TlsProtocol { get; private set; }

    public SslApplicationProtocol ApplicationProtocol { get; private set; }

    public async Task<ScriptedMessage> ReadMessageAsync(CancellationToken cancellationToken = default)
    {
        byte[] header = new byte[8];
        byte type = 0;
        byte firstStatus = 0;
        bool first = true;
        var payload = new List<byte>();
        while (true)
        {
            await _stream.ReadExactlyAsync(header, cancellationToken);
            if (first)
            {
                type = header[0];
                firstStatus = header[1];
                first = false;
            }

            byte[] body = new byte[BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(2)) - 8];
            await _stream.ReadExactlyAsync(body, cancellationToken);
            payload.AddRange(body);
            if ((header[1] & 0x01) != 0)
            {
                var message = new ScriptedMessage(type, firstStatus, payload.ToArray());
                lock (_received)
                {
                    _received.Add(message);
                }

                return message;
            }
        }
    }

    public Task SendPreLoginAnswerAsync(
        EncryptionOption encryption,
        uint version = 0x10000000,
        bool acknowledgeInstance = true,
        CancellationToken cancellationToken = default
    )
    {
        byte[] versionBytes = new byte[6];
        BinaryPrimitives.WriteUInt32BigEndian(versionBytes, version);
        (byte Token, byte[] Data)[] options =
        [
            (PreLoginMessage.VersionOption, versionBytes),
            (PreLoginMessage.EncryptionOptionToken, [(byte)encryption]),
            (PreLoginMessage.InstanceOption, [acknowledgeInstance ? (byte)0 : (byte)1]),
        ];
        int offset = options.Length * 5 + 1;
        var table = new List<byte>();
        var data = new List<byte>();
        foreach ((byte token, byte[] bytes) in options)
        {
            table.Add(token);
            table.AddRange(SqlServerScriptedStream.UInt16BigEndian((ushort)(offset + data.Count)));
            table.AddRange(SqlServerScriptedStream.UInt16BigEndian((ushort)bytes.Length));
            data.AddRange(bytes);
        }

        table.Add(PreLoginMessage.Terminator);
        return SendMessageAsync(0x04, [.. table, .. data], cancellationToken);
    }

    // The server side of TLS inside PRELOGIN packets, with the scripted certificate; afterwards every message is TLS.
    public async Task StartTlsAsync(CancellationToken cancellationToken = default)
    {
        var framing = new TlsPreLoginStream(_network);
        var tls = new SslStream(framing, leaveInnerStreamOpen: true);
        await tls.AuthenticateAsServerAsync(
            new SslServerAuthenticationOptions
            {
                ServerCertificate = SqlServerScriptedServer.Certificate,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            },
            cancellationToken
        );
        framing.Framing = false;
        TlsProtocol = tls.SslProtocol;
        ApplicationProtocol = tls.NegotiatedApplicationProtocol;
        _stream = tls;
    }

    // The server side of Encrypt=Strict (TDS 8.0): TLS first on the raw socket, ALPN tds/8.0 selected when offered.
    public async Task StartStrictTlsAsync(CancellationToken cancellationToken = default)
    {
        var tls = new SslStream(_network, leaveInnerStreamOpen: true);
        await tls.AuthenticateAsServerAsync(
            new SslServerAuthenticationOptions
            {
                ServerCertificate = SqlServerScriptedServer.Certificate,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                ApplicationProtocols = [Tds80],
            },
            cancellationToken
        );
        TlsProtocol = tls.SslProtocol;
        ApplicationProtocol = tls.NegotiatedApplicationProtocol;
        _stream = tls;
    }

    public static SslApplicationProtocol Tds80 { get; } = new("tds/8.0");

    // One TLS record read from the socket as it arrives (the client's ClientHello under Strict), never answered.
    public async Task<byte[]> ReadTlsRecordAsync(CancellationToken cancellationToken = default)
    {
        byte[] header = new byte[5];
        await _network.ReadExactlyAsync(header, cancellationToken);
        byte[] record = new byte[5 + BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(3))];
        header.CopyTo(record, 0);
        await _network.ReadExactlyAsync(record.AsMemory(5), cancellationToken);
        return record;
    }

    // Returns to the socket after login-only encryption.
    public void StopTls() => _stream = _network;

    // Pre-login (ENCRYPT_ON), TLS, LOGIN7, the login's answer and the session check's @@OPTIONS.
    public async Task AcceptLoginAsync(
        int options = DefaultOptions,
        uint tdsVersion = 0x74000004,
        byte major = 16,
        CancellationToken cancellationToken = default
    )
    {
        await ReadMessageAsync(cancellationToken);
        await SendPreLoginAnswerAsync(EncryptionOption.On, cancellationToken: cancellationToken);
        await StartTlsAsync(cancellationToken);
        Login = (await ReadMessageAsync(cancellationToken)).Payload;
        await SendAsync(LoginAnswer(tdsVersion, major), cancellationToken);
        await AnswerSessionCheckAsync(options, cancellationToken);
    }

    // Encrypt=Strict: TLS first, then pre-login (answered with the given encryption value), LOGIN7, the login's answer
    // and the session check, all under TLS.
    public async Task AcceptStrictLoginAsync(
        EncryptionOption answer = EncryptionOption.On,
        uint tdsVersion = 0x08000000,
        CancellationToken cancellationToken = default
    )
    {
        await StartStrictTlsAsync(cancellationToken);
        await ReadMessageAsync(cancellationToken);
        await SendPreLoginAnswerAsync(answer, cancellationToken: cancellationToken);
        Login = (await ReadMessageAsync(cancellationToken)).Payload;
        await SendAsync(LoginAnswer(tdsVersion), cancellationToken);
        await AnswerSessionCheckAsync(cancellationToken: cancellationToken);
    }

    public static TdsTokenBuilder LoginAnswer(uint tdsVersion = 0x74000004, byte major = 16) =>
        new TdsTokenBuilder()
            .LoginAck(tdsVersion, major, 0, 4_135)
            .EnvChange(EnvChangeType.Database, "darkraise", "master")
            .EnvChange(EnvChangeType.Language, "us_english", "")
            .EnvChange(EnvChangeType.PacketSize, "8000", "4096")
            .EnvChange(EnvChangeType.Collation, TdsTokenBuilder.DefaultCollation, [])
            .Done(0, 0);

    public async Task AnswerSessionCheckAsync(int options = DefaultOptions, CancellationToken cancellationToken = default)
    {
        PacketSize = 8000;
        await ReadMessageAsync(cancellationToken);
        await SendAsync(
            new TdsTokenBuilder().ColMetadata(new ColumnSpec("", TdsTokenBuilder.Types.IntN, 4)).Row(options).Done(0x0010, 1),
            cancellationToken
        );
    }

    public Task SendAsync(TdsTokenBuilder tokens, CancellationToken cancellationToken = default) =>
        SendMessageAsync(0x04, tokens.ToArray(), cancellationToken);

    // One tabular-result packet with the given status: 0 leaves the message open, so a response can stop before its end.
    public async Task SendPacketAsync(byte status, TdsTokenBuilder tokens, CancellationToken cancellationToken = default)
    {
        byte[] packet = SqlServerScriptedStream.Packet(0x04, status, tokens.ToArray());
        packet[6] = ++_packetId;
        await _stream.WriteAsync(packet, cancellationToken);
        await _stream.FlushAsync(cancellationToken);
    }

    public async Task SendMessageAsync(byte type, byte[] payload, CancellationToken cancellationToken = default)
    {
        int chunk = PacketSize - 8;
        int position = 0;
        do
        {
            int count = Math.Min(chunk, payload.Length - position);
            bool last = position + count == payload.Length;
            byte[] packet = SqlServerScriptedStream.Packet(
                type,
                last ? (byte)0x01 : (byte)0x00,
                payload[position..(position + count)]
            );
            packet[6] = ++_packetId;
            await _stream.WriteAsync(packet, cancellationToken);
            position += count;
        } while (position < payload.Length);

        await _stream.FlushAsync(cancellationToken);
    }

    public Task CloseAsync()
    {
        try
        {
            _socket.Shutdown(SocketShutdown.Both);
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException)
        {
            // Already gone.
        }

        Dispose();
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        if (!ReferenceEquals(_stream, _network))
        {
            _stream.Dispose();
        }

        _network.Dispose();
    }
}
