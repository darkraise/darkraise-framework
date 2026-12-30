using System.Buffers.Binary;
using System.Net;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;

namespace Darkraise.Tests.Data.Drivers.Postgres;

public sealed class TlsTests : IDisposable
{
    private const string Password = "S3cr3t-tls";
    private const int SslRequestCode = 80877103;
    private const int Protocol30 = 196608;
    private const byte HandshakeRecord = 0x16;

    private readonly string _root = Path.Combine(Path.GetTempPath(), $"darkraise-tls-{Guid.NewGuid():N}.pem");
    private readonly X509Certificate2 _certificate;

    public TlsTests() => _certificate = ServerCertificate(_root);

    public void Dispose()
    {
        _certificate.Dispose();
        File.Delete(_root);
    }

    [Fact]
    public async Task A_server_refusing_tls_under_require_names_disable()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.ReadStartupAsync(cancellation);
                await session.SendRawAsync(new[] { (byte)'N' }, cancellation);
                await session.ReadStartupAsync(cancellation);
            }
        );

        Exception? error = await OpenAsync(server, Options(server.Port, PostgresSslMode.Require), timeout.Token);

        var refused = Assert.IsType<DatabaseConnectionException>(error);
        Assert.Contains("SSL Mode=Disable", refused.Message, StringComparison.Ordinal);
        Assert.False(refused.IsTransient);
        ReceivedMessage request = Assert.Single(Assert.Single(server.Sessions).Received);
        Assert.Equal(SslRequestCode, BinaryPrimitives.ReadInt32BigEndian(request.Body));
    }

    [Fact]
    public async Task Prefer_falls_back_to_plaintext_on_N()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.ReadStartupAsync(cancellation);
                await session.SendRawAsync(new[] { (byte)'N' }, cancellation);
                await session.ReadStartupAsync(cancellation);
                await session.SendAuthenticationOkAsync(cancellation);
                await session.SendReadyForQueryAsync((byte)'I', cancellation);
                await session.ReadMessageAsync(cancellation);
            }
        );

        bool? overTls = null;
        Exception? error = await OpenAsync(
            server,
            Options(server.Port, PostgresSslMode.Prefer),
            timeout.Token,
            connection => overTls = connection.UsesTls
        );

        Assert.Null(error);
        Assert.False(overTls);
        IReadOnlyList<ReceivedMessage> received = Assert.Single(server.Sessions).Received;
        Assert.Equal(SslRequestCode, BinaryPrimitives.ReadInt32BigEndian(received[0].Body));
        Assert.Equal(Protocol30, BinaryPrimitives.ReadInt32BigEndian(received[1].Body));
    }

    [Fact]
    public async Task An_answer_other_than_S_or_N_fails_without_echo()
    {
        const string marker = "echo-marker-7f3a";
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.ReadStartupAsync(cancellation);
                await session.SendRawAsync(Encoding.ASCII.GetBytes("E" + marker), cancellation);
                await session.ReadStartupAsync(cancellation);
            }
        );

        Exception? error = await OpenAsync(server, Options(server.Port, PostgresSslMode.Require), timeout.Token);

        var protocol = Assert.IsType<DatabaseProtocolException>(error);
        Assert.DoesNotContain(marker, protocol.Message, StringComparison.Ordinal);
        Assert.Contains("SSLRequest", protocol.Message, StringComparison.Ordinal);
        Assert.Single(Assert.Single(server.Sessions).Received);
    }

    // The server sends the first byte of its TLS ServerHello together with 'S', before the client's ClientHello: a
    // driver that read past 'S' would swallow it and the handshake would fail.
    [Fact]
    public async Task Ssl_request_answer_is_read_unbuffered()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await using SslStream tls = await AcceptTlsAsync(session, sendFirstByteEarly: true, cancellation);
                await ReadStartupAsync(tls, cancellation);
                await SendAsync(tls, Backend.Message('R', Backend.Int32(0)), cancellation);
                await SendAsync(tls, Backend.Message('Z', [(byte)'I']), cancellation);
                await ReadMessageAsync(tls, cancellation);
            }
        );
        PostgresSourceOptions options = Options(server.Port, PostgresSslMode.VerifyFull);
        options.RootCertificate = _root;

        bool? overTls = null;
        Exception? error = await OpenAsync(server, options, timeout.Token, connection => overTls = connection.UsesTls);

        Assert.Null(error);
        Assert.True(overTls);
    }

    [Fact]
    public async Task A_cleartext_password_is_sent_inside_tls()
    {
        byte[]? password = null;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await using SslStream tls = await AcceptTlsAsync(session, sendFirstByteEarly: false, cancellation);
                await ReadStartupAsync(tls, cancellation);
                await SendAsync(tls, Backend.Message('R', Backend.Int32(3)), cancellation);
                (byte type, byte[] body) = await ReadMessageAsync(tls, cancellation);
                Assert.Equal((byte)'p', type);
                password = body;
                await SendAsync(tls, Backend.Message('R', Backend.Int32(0)), cancellation);
                await SendAsync(tls, Backend.Message('Z', [(byte)'I']), cancellation);
                await ReadMessageAsync(tls, cancellation);
            }
        );
        PostgresSourceOptions options = Options(server.Port, PostgresSslMode.Require);
        options.TrustServerCertificate = true;

        Exception? error = await OpenAsync(server, options, timeout.Token);

        Assert.Null(error);
        Assert.Equal(Backend.CString(Password), password);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("empty")]
    [InlineData("not pem")]
    public async Task A_root_certificate_that_cannot_be_read_fails_before_the_handshake(string file)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-root-{Guid.NewGuid():N}.pem");
        if (file != "missing")
        {
            File.WriteAllText(path, file == "empty" ? "" : "not a certificate\n");
        }

        try
        {
            await using ScriptedServer server = await ScriptedServer.StartAsync(
                async (session, cancellation) =>
                {
                    await session.ReadStartupAsync(cancellation);
                    await session.SendRawAsync(new[] { (byte)'S' }, cancellation);
                    try
                    {
                        await session.ReadStartupAsync(cancellation);
                    }
                    catch (IOException)
                    {
                        // The client closed the connection without a handshake.
                    }
                }
            );
            PostgresSourceOptions options = Options(server.Port, PostgresSslMode.VerifyFull);
            options.RootCertificate = path;

            Exception? error = await OpenAsync(server, options, timeout.Token);

            var refused = Assert.IsType<DatabaseConnectionException>(error);
            Assert.False(refused.IsTransient);
            Assert.Contains("Root Certificate", refused.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(path, refused.Message, StringComparison.Ordinal);
            ReceivedMessage request = Assert.Single(Assert.Single(server.Sessions).Received);
            Assert.Equal(SslRequestCode, BinaryPrimitives.ReadInt32BigEndian(request.Body));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task An_untrusted_certificate_fails_before_the_startup_message()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                try
                {
                    await using SslStream tls = await AcceptTlsAsync(session, sendFirstByteEarly: false, cancellation);
                    await ReadStartupAsync(tls, cancellation);
                }
                catch (Exception e) when (e is AuthenticationException or IOException)
                {
                    // The client rejected the certificate and closed the connection.
                }
            }
        );

        Exception? error = await OpenAsync(server, Options(server.Port, PostgresSslMode.Require), timeout.Token);

        var rejected = Assert.IsType<DatabaseConnectionException>(error);
        Assert.Contains(nameof(SslPolicyErrors.RemoteCertificateChainErrors), rejected.Message, StringComparison.Ordinal);
        Assert.Contains("Root Certificate", rejected.Message, StringComparison.Ordinal);
        Assert.Contains("Trust Server Certificate", rejected.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Password, rejected.Message, StringComparison.Ordinal);
        Assert.False(rejected.IsTransient);
        Assert.Single(Assert.Single(server.Sessions).Received);
    }

    [Fact]
    public async Task A_cancel_goes_over_tls_when_the_connection_does()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var cancelled = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        int sessions = 0;
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                // AcceptTlsAsync asserts that the socket starts with an SSLRequest, the cancel socket included.
                await using SslStream tls = await AcceptTlsAsync(session, sendFirstByteEarly: false, cancellation);
                if (Interlocked.Increment(ref sessions) > 1)
                {
                    byte[] length = new byte[4];
                    await tls.ReadExactlyAsync(length, cancellation);
                    byte[] request = new byte[BinaryPrimitives.ReadInt32BigEndian(length) - 4];
                    await tls.ReadExactlyAsync(request, cancellation);
                    cancelled.TrySetResult(request);
                    // The driver reads the cancel socket to its end; SslStream leaves the socket open.
                    await session.CloseAsync();
                    return;
                }

                await ReadStartupAsync(tls, cancellation);
                await SendAsync(tls, Backend.Message('R', Backend.Int32(0)), cancellation);
                await SendAsync(tls, Backend.Message('K', Backend.Int32(42), [1, 2, 3, 4]), cancellation);
                await SendAsync(tls, Backend.Message('Z', [(byte)'I']), cancellation);
                while ((await ReadMessageAsync(tls, cancellation)).Type != (byte)'S') { }
                await cancelled.Task.WaitAsync(cancellation);
                await SendAsync(
                    tls,
                    Backend.Join(
                        Backend.Message('E', Backend.Fields(('S', "ERROR"), ('V', "ERROR"), ('C', "57014"), ('M', "canceled"))),
                        Backend.Message('Z', [(byte)'I'])
                    ),
                    cancellation
                );
                await ReadMessageAsync(tls, cancellation);
            }
        );
        PostgresSourceOptions options = Options(server.Port, PostgresSslMode.Require);
        options.TrustServerCertificate = true;
        // It bounds the cancel's TLS handshake too, which the default 2 s can miss on a loaded host.
        options.CancellationTimeout = TimeSpan.FromSeconds(20);

        await using (var source = new PostgresSource(options))
        {
            await using DatabaseConnection connection = await source.OpenConnectionAsync(timeout.Token);
            DatabaseCommand command = connection.CreateCommand("SELECT pg_sleep(10)");
            command.Timeout = TimeSpan.FromMilliseconds(200);
            await Assert.ThrowsAsync<DatabaseTimeoutException>(() => command.ExecuteAsync(timeout.Token).AsTask());
        }

        await server.WhenScriptsCompleteAsync().WaitAsync(timeout.Token);
        byte[] cancel = await cancelled.Task;
        Assert.Equal(80877102, BinaryPrimitives.ReadInt32BigEndian(cancel));
        Assert.Equal(42, BinaryPrimitives.ReadInt32BigEndian(cancel.AsSpan(4)));
        Assert.Equal([1, 2, 3, 4], cancel[8..]);
    }

    private static async Task<Exception?> OpenAsync(
        ScriptedServer server,
        PostgresSourceOptions options,
        CancellationToken cancellation,
        Action<PostgresConnection>? inspect = null
    )
    {
        Exception? error = null;
        await using (var source = new PostgresSource(options))
        {
            try
            {
                var connection = (PostgresConnection)await source.OpenConnectionAsync(cancellation);
                inspect?.Invoke(connection);
                await connection.DisposeAsync();
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                error = e;
            }
        }

        await server.WhenScriptsCompleteAsync().WaitAsync(cancellation);
        return error;
    }

    private async Task<SslStream> AcceptTlsAsync(ScriptedSession session, bool sendFirstByteEarly, CancellationToken cancellation)
    {
        ReceivedMessage? request = await session.ReadStartupAsync(cancellation);
        Assert.Equal(SslRequestCode, BinaryPrimitives.ReadInt32BigEndian(request!.Value.Body));
        Stream transport = session.Stream;
        if (sendFirstByteEarly)
        {
            await session.SendRawAsync(new[] { (byte)'S', HandshakeRecord }, cancellation);
            transport = new FirstByteAlreadySent(session.Stream, HandshakeRecord);
        }
        else
        {
            await session.SendRawAsync(new[] { (byte)'S' }, cancellation);
        }

        var tls = new SslStream(transport, leaveInnerStreamOpen: true);
        try
        {
            await tls.AuthenticateAsServerAsync(
                new SslServerAuthenticationOptions { ServerCertificate = _certificate },
                cancellation
            );
            return tls;
        }
        catch
        {
            await tls.DisposeAsync();
            throw;
        }
    }

    private static async Task ReadStartupAsync(Stream stream, CancellationToken cancellation)
    {
        byte[] length = new byte[4];
        await stream.ReadExactlyAsync(length, cancellation);
        byte[] body = new byte[BinaryPrimitives.ReadInt32BigEndian(length) - 4];
        await stream.ReadExactlyAsync(body, cancellation);
        Assert.Equal(Protocol30, BinaryPrimitives.ReadInt32BigEndian(body));
    }

    private static async Task<(byte Type, byte[] Body)> ReadMessageAsync(Stream stream, CancellationToken cancellation)
    {
        byte[] header = new byte[5];
        await stream.ReadExactlyAsync(header, cancellation);
        byte[] body = new byte[BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(1)) - 4];
        await stream.ReadExactlyAsync(body, cancellation);
        return (header[0], body);
    }

    private static async Task SendAsync(Stream stream, byte[] message, CancellationToken cancellation)
    {
        await stream.WriteAsync(message, cancellation);
        await stream.FlushAsync(cancellation);
    }

    private static PostgresSourceOptions Options(int port, PostgresSslMode mode) =>
        new()
        {
            Host = "127.0.0.1",
            Port = port,
            Database = "db",
            Username = "user",
            Password = Password,
            SslMode = mode,
            // These tests inspect the connection itself, which only an unpooled source hands out.
            Pooling = false,
        };

    // A self-signed server certificate for 127.0.0.1, its PEM written to rootPath for Root Certificate.
    private static X509Certificate2 ServerCertificate(string rootPath)
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=Darkraise scripted server", key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], critical: false));
        using X509Certificate2 created = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddMinutes(-5),
            DateTimeOffset.UtcNow.AddDays(1)
        );
        File.WriteAllText(rootPath, created.ExportCertificatePem());
        // Windows' TLS stack needs a key it can find again, which an ephemeral key is not.
        return X509CertificateLoader.LoadPkcs12(created.Export(X509ContentType.Pfx), null);
    }

    // The server's transport after it sent the first byte of its first TLS record early: that byte is dropped from the
    // first write, which must begin with it.
    private sealed class FirstByteAlreadySent(Stream inner, byte first) : Stream
    {
        private bool _dropped;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            inner.ReadAsync(buffer, cancellationToken);

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            inner.ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override void Write(byte[] buffer, int offset, int count) =>
            inner.Write(Strip(buffer.AsMemory(offset, count)).Span);

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            inner.WriteAsync(Strip(buffer), cancellationToken);

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override void Flush() => inner.Flush();

        public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        private ReadOnlyMemory<byte> Strip(ReadOnlyMemory<byte> buffer)
        {
            if (_dropped || buffer.IsEmpty)
            {
                return buffer;
            }

            Assert.Equal(first, buffer.Span[0]);
            _dropped = true;
            return buffer[1..];
        }
    }
}
