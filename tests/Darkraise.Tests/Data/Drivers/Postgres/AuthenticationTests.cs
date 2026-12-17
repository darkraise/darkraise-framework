using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;
using Darkraise.Data.Drivers.Postgres.Authentication;
using Darkraise.Data.Drivers.Postgres.Protocol;
using Darkraise.Logging;

namespace Darkraise.Tests.Data.Drivers.Postgres;

public sealed class AuthenticationTests
{
    private const string Password = "S3cr3t-pässword";
    private const string Salt = "W22ZaJ0SNY7soEsUEjb6gQ==";
    private const string VectorNonce = "rOprNGfwEbeRWgbNEkqO";
    private const string VectorServerFirst =
        "r=rOprNGfwEbeRWgbNEkqO%hvYDpWUa2RaTCAfuxFIlj)hNlF$k0,s=W22ZaJ0SNY7soEsUEjb6gQ==,i=4096";

    [Fact]
    public void Scram_matches_the_rfc_7677_vector()
    {
        var scram = new ScramSha256("user", "pencil", VectorNonce, maxIterations: 100_000);

        Assert.Equal("n,,n=user,r=rOprNGfwEbeRWgbNEkqO", Ascii(scram.ClientFirstMessage()));
        Assert.Equal(
            "c=biws,r=rOprNGfwEbeRWgbNEkqO%hvYDpWUa2RaTCAfuxFIlj)hNlF$k0,p=dHzbZapWIk4jUhN+Ute9ytag9zjfMHgsqmmiz7AndVQ=",
            Ascii(scram.ClientFinalMessage(Bytes(VectorServerFirst)))
        );
        Assert.Equal("6rriTRBi23WpRR/wtup+mMhUZUn/dB5nLTJRsjl95G4=", Convert.ToBase64String(scram.ExpectedServerSignature));
        scram.VerifyServerFinal(Bytes("v=6rriTRBi23WpRR/wtup+mMhUZUn/dB5nLTJRsjl95G4="));
    }

    [Fact]
    public async Task Scram_completes_against_a_scripted_server()
    {
        Outcome outcome = await RunAsync(ScramServer(nonce => $"r={nonce}srv,s={Salt},i=4096", ServerSignature));

        Assert.Null(outcome.Error);
        Assert.Equal((byte)'p', outcome.Received[^1].Type);
        Assert.StartsWith("c=biws,r=", Ascii(outcome.Received[^1].Body));
    }

    [Fact]
    public async Task Scram_rejects_a_wrong_server_signature()
    {
        Outcome outcome = await RunAsync(
            ScramServer(nonce => $"r={nonce}srv,s={Salt},i=4096", (_, _) => "v=" + Convert.ToBase64String(new byte[32]))
        );

        AssertRefused(outcome, "server signature");
    }

    [Fact]
    public async Task Scram_refuses_ok_before_the_server_final()
    {
        Outcome outcome = await RunAsync(ScramServer(nonce => $"r={nonce}srv,s={Salt},i=4096", serverFinal: null));

        AssertRefused(outcome, "out of sequence");
    }

    [Fact]
    public async Task Scram_rejects_a_foreign_nonce()
    {
        Outcome outcome = await RunAsync(ScramServer(_ => $"r=AAAAAAAAAAAAAAAAAAAAAAAAsrv,s={Salt},i=4096", ServerSignature));

        AssertRefused(outcome, "nonce");
        Assert.Equal(2, outcome.Received.Count);
    }

    [Fact]
    public async Task Scram_refuses_an_iteration_count_above_the_cap_quickly()
    {
        Outcome outcome = await RunAsync(ScramServer(nonce => $"r={nonce}srv,s={Salt},i=2147483647", ServerSignature));

        AssertRefused(outcome, "MaxScramIterations");
        Assert.Contains("2147483647 iterations", outcome.Error!.Message, StringComparison.Ordinal);
        // The iterations this excludes take minutes.
        Assert.True(outcome.Elapsed < TimeSpan.FromSeconds(10), $"took {outcome.Elapsed}");
    }

    [Theory]
    [InlineData("s=W22ZaJ0SNY7soEsUEjb6gQ==,i=4096")]
    [InlineData("m=ext,r={0}srv,s=W22ZaJ0SNY7soEsUEjb6gQ==,i=4096")]
    [InlineData("r={0}srv,s=not*base64,i=4096")]
    [InlineData("r={0}srv,s=,i=4096")]
    [InlineData("r={0}srv,s=W22ZaJ0SNY7soEsUEjb6gQ==,i=0")]
    [InlineData("r={0}srv,s=W22ZaJ0SNY7soEsUEjb6gQ==,i=99999999999")]
    [InlineData("r={0}srv,s=W22ZaJ0SNY7soEsUEjb6gQ==,i=-1")]
    [InlineData("r={0}srv,s=W22ZaJ0SNY7soEsUEjb6gQ==")]
    [InlineData("r={0}s rv,s=W22ZaJ0SNY7soEsUEjb6gQ==,i=4096")]
    [InlineData("r={0},s=W22ZaJ0SNY7soEsUEjb6gQ==,i=4096")]
    public void Scram_refuses_a_malformed_server_first(string format)
    {
        var scram = new ScramSha256("*", Password, VectorNonce, maxIterations: 100_000);

        var error = Assert.Throws<DatabaseConnectionException>(() =>
            scram.ClientFinalMessage(Bytes(string.Format(System.Globalization.CultureInfo.InvariantCulture, format, VectorNonce)))
        );

        Assert.Contains("server-first", error.Message, StringComparison.Ordinal);
        Assert.False(error.IsTransient);
    }

    [Theory]
    [InlineData("", "it is empty")]
    [InlineData("x=1", "server-final")]
    [InlineData("v=***", "server-final")]
    [InlineData("v=AAAA", "server signature")]
    [InlineData("e=invalid-proof", "(invalid-proof)")]
    [InlineData("e=S3cr3t", "rejected the SCRAM exchange.")]
    public void Scram_refuses_a_bad_server_final(string serverFinal, string expected)
    {
        var scram = new ScramSha256("*", Password, VectorNonce, maxIterations: 100_000);
        scram.ClientFinalMessage(Bytes(VectorServerFirst));

        var error = Assert.Throws<DatabaseConnectionException>(() => scram.VerifyServerFinal(Bytes(serverFinal)));

        Assert.Contains(expected, error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("S3cr3t", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cleartext_is_never_sent_without_tls()
    {
        Outcome outcome = await RunAsync(
            async (session, cancellationToken) =>
            {
                await session.ReadStartupAsync(cancellationToken);
                await session.SendAuthenticationAsync(3, default, cancellationToken);
                await session.ReadMessageAsync(cancellationToken);
            }
        );

        AssertRefused(outcome, "cleartext password over a connection without TLS");
        Assert.Equal(0, Assert.Single(outcome.Received).Type);
    }

    [Fact]
    public async Task Cleartext_is_sent_over_tls()
    {
        var stream = new ScriptedStream(
            Backend.Join(Backend.Message('R', Backend.Int32(3)), Backend.Message('R', Backend.Int32(0)))
        );

        await AuthenticateAsync(stream, overTls: true);

        Assert.Equal(PasswordMessage(Password), stream.Written);
    }

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Security",
        "CA5351:Do Not Use Broken Cryptographic Algorithms",
        Justification = "The expected digest of PostgreSQL's md5 method is computed independently of the driver."
    )]
    public async Task Md5_answers_the_documented_digest()
    {
        byte[] salt = [1, 2, 3, 4];
        string inner = Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes("secretpostgres")));
        string expected = "md5" + Convert.ToHexStringLower(MD5.HashData([.. Encoding.ASCII.GetBytes(inner), .. salt]));
        var stream = new ScriptedStream(
            Backend.Join(Backend.Message('R', Backend.Int32(5), salt), Backend.Message('R', Backend.Int32(0)))
        );

        await AuthenticateAsync(stream, overTls: false, Options("postgres", "secret"));

        Assert.Equal(expected, Md5Password.Compute("postgres", "secret", salt));
        Assert.Equal(PasswordMessage(expected), stream.Written);
    }

    // The password is longer than the writer's first buffer: no copy of it stays in an outgrown one.
    [Theory]
    [InlineData(3, false)]
    [InlineData(3, true)]
    [InlineData(5, false)]
    [InlineData(5, true)]
    public async Task A_sent_credential_is_erased(int code, bool sendFails)
    {
        string password = new('s', MessageWriter.InitialBufferSize + 1_000);
        var stream = new KeepingStream(
            Backend.Join(
                Backend.Message('R', Backend.Int32(code), code == 5 ? [1, 2, 3, 4] : []),
                Backend.Message('R', Backend.Int32(0))
            ),
            sendFails
        );
        PostgresSourceOptions options = Options("user", password);
        using var reader = new MessageReader(stream, options.Limits);
        using var writer = new MessageWriter();
        bool moved = false;
        DatabaseBuffers.RequestedForTests = _ => moved |= writer.Written.Span.IndexOf("ssss"u8) >= 0;
        try
        {
            Task run = Authenticator.RunAsync(reader, writer, stream, options, overTls: true, CancellationToken.None);
            if (sendFails)
            {
                await Assert.ThrowsAsync<DatabaseConnectionException>(() => run);
            }
            else
            {
                await run;
            }
        }
        finally
        {
            DatabaseBuffers.RequestedForTests = null;
        }

        Assert.False(moved);
        Assert.NotEqual(0, stream.Sent.Length);
        Assert.Equal(new byte[stream.Sent.Length], stream.Sent.ToArray());
    }

    [Theory]
    [InlineData(7, "GSS")]
    [InlineData(9, "SSPI")]
    [InlineData(10, "SCRAM-SHA-256-PLUS")]
    [InlineData(2, "Kerberos V5")]
    [InlineData(42, "code 42")]
    public async Task Unsupported_methods_name_themselves(int code, string name)
    {
        byte[] data = code == 10 ? Backend.Join(Backend.CString("SCRAM-SHA-256-PLUS"), [0]) : [];
        var stream = new ScriptedStream(Backend.Message('R', Backend.Int32(code), data));

        var error = await Assert.ThrowsAsync<DatabaseConnectionException>(() => AuthenticateAsync(stream, overTls: true));

        Assert.Contains(name, error.Message, StringComparison.Ordinal);
        Assert.False(error.IsTransient);
        Assert.Empty(stream.Written);
    }

    [Fact]
    public async Task A_server_error_becomes_the_inner_exception_without_its_text()
    {
        var stream = new ScriptedStream(
            Backend.Message(
                'E',
                Backend.Fields(
                    ('S', "FATAL"),
                    ('V', "FATAL"),
                    ('C', "28P01"),
                    ('M', "password authentication failed"),
                    ('D', "detail")
                )
            )
        );

        var error = await Assert.ThrowsAsync<DatabaseConnectionException>(() => AuthenticateAsync(stream, overTls: true));

        var server = Assert.IsType<DatabaseServerException>(error.InnerException);
        Assert.Equal("28P01", server.SqlState);
        Assert.Equal("password authentication failed", server.MessageText);
        Assert.Null(server.Detail);
        Assert.DoesNotContain("password authentication failed", error.Message, StringComparison.Ordinal);
        Assert.Contains("28P01", error.Message, StringComparison.Ordinal);
        Assert.False(error.IsTransient);
    }

    [Fact]
    public async Task Too_many_connections_is_transient()
    {
        var stream = new ScriptedStream(
            Backend.Message('E', Backend.Fields(('S', "FATAL"), ('C', "53300"), ('M', "sorry, too many clients already")))
        );

        var error = await Assert.ThrowsAsync<DatabaseConnectionException>(() => AuthenticateAsync(stream, overTls: true));

        Assert.True(error.IsTransient);
    }

    [Fact]
    public async Task A_missing_password_is_named_without_sending_anything()
    {
        var stream = new ScriptedStream(Backend.Message('R', Backend.Int32(5), [1, 2, 3, 4]));

        var error = await Assert.ThrowsAsync<DatabaseConnectionException>(() =>
            AuthenticateAsync(stream, overTls: true, Options("user", null))
        );

        Assert.Contains("Password is not set", error.Message, StringComparison.Ordinal);
        Assert.Empty(stream.Written);
    }

    [Theory]
    [InlineData('\0')]
    [InlineData('\uD800')]
    public async Task A_password_the_protocol_cannot_carry_is_refused_without_quoting_it(char bad)
    {
        // Built here: xUnit's serialisation turns a lone surrogate in a string argument into U+FFFD.
        string password = $"S3cr3t{bad}x";
        var stream = new ScriptedStream(Backend.Message('R', Backend.Int32(3)));

        var error = await Assert.ThrowsAsync<DatabaseConnectionException>(() =>
            AuthenticateAsync(stream, overTls: true, Options("user", password))
        );

        Assert.Contains("Password", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("S3cr3t", error.ToString(), StringComparison.Ordinal);
        Assert.Null(error.InnerException);
        Assert.Empty(stream.Written);
    }

    [Fact]
    public void Non_ascii_passwords_are_normalised_when_possible()
    {
        string Final(string password, Func<string, string?>? normaliser) =>
            Ascii(new ScramSha256("*", password, VectorNonce, 100_000, normaliser).ClientFinalMessage(Bytes(VectorServerFirst)));

        bool NotNormalised(string password, Func<string, string?>? normaliser) =>
            new ScramSha256("*", password, VectorNonce, 100_000, normaliser).NotNormalised;

        string ligature = "ﬁ";
        string unchanged = Final(ligature, static p => p);

        Assert.Equal(unchanged, Final(ligature, static _ => throw new PlatformNotSupportedException()));
        Assert.Equal(unchanged, Final(ligature, static _ => null));
        Assert.NotEqual(Final("fi", static p => p), unchanged);
        Assert.Equal(Final("pencil", static p => p), Final("pencil", static _ => throw new InvalidOperationException("called")));

        Assert.True(NotNormalised(ligature, static _ => throw new PlatformNotSupportedException()));
        Assert.True(NotNormalised(ligature, static _ => null));
        Assert.False(NotNormalised(ligature, static _ => "fi"));
        Assert.False(NotNormalised("pencil", static _ => null));
    }

    [Fact]
    public void Non_ascii_passwords_are_normalised_to_nfkc()
    {
        Assert.SkipUnless(CanNormalise(), "this runtime cannot normalise (InvariantGlobalization)");

        string Final(string password) =>
            Ascii(new ScramSha256("*", password, VectorNonce, 100_000).ClientFinalMessage(Bytes(VectorServerFirst)));

        Assert.Equal(Final("fi"), Final("ﬁ"));
        Assert.False(new ScramSha256("*", "ﬁ", VectorNonce, 100_000).NotNormalised);
    }

    [Fact]
    public async Task An_unnormalisable_password_is_logged_without_its_text()
    {
        const string password = "ﬁü";
        var logger = new CapturingLogger();

        Outcome outcome = await RunAsync(
            ScramServer(nonce => $"r={nonce}srv,s={Salt},i=4096", (_, auth) => SignatureFor(password, auth)),
            password,
            options =>
            {
                options.Logger = logger;
                options.ScramNormaliserForTests = static _ => throw new PlatformNotSupportedException();
            }
        );

        Assert.Null(outcome.Error);
        string warning = Assert.Single(logger.Entries, e => e.Level == LogLevel.Warning).Message;
        Assert.Equal(
            "The SCRAM password is not ASCII and this runtime cannot normalise it; it is sent unnormalised, which "
                + "fails unless it is already in SASLprep form.",
            warning
        );
        Assert.DoesNotContain("ﬁ", warning, StringComparison.Ordinal);
        Assert.DoesNotContain("ü", warning, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_normalised_non_ascii_password_logs_no_warning()
    {
        var logger = new CapturingLogger();

        Outcome outcome = await RunAsync(
            ScramServer(nonce => $"r={nonce}srv,s={Salt},i=4096", (_, auth) => SignatureFor("fi", auth)),
            "ﬁ",
            options =>
            {
                options.Logger = logger;
                options.ScramNormaliserForTests = static _ => "fi";
            }
        );

        Assert.Null(outcome.Error);
        Assert.DoesNotContain(logger.Entries, e => e.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task A_write_failure_is_a_connection_exception()
    {
        var stream = new WriteFailingStream(Backend.Message('R', Backend.Int32(5), [1, 2, 3, 4]));

        var error = await Assert.ThrowsAsync<DatabaseConnectionException>(() => AuthenticateAsync(stream, overTls: false));

        Assert.IsType<IOException>(error.InnerException);
        Assert.False(error.IsTransient);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(10)]
    public async Task Only_ok_may_follow_a_sent_credential(int second)
    {
        byte[] data = second switch
        {
            5 => [1, 2, 3, 4],
            10 => Backend.Join(Backend.CString("SCRAM-SHA-256"), [0]),
            _ => [],
        };
        var stream = new ScriptedStream(
            Backend.Join(Backend.Message('R', Backend.Int32(5), [1, 2, 3, 4]), Backend.Message('R', Backend.Int32(second), data))
        );

        var error = await Assert.ThrowsAsync<DatabaseConnectionException>(() => AuthenticateAsync(stream, overTls: true));

        Assert.Contains("out of sequence", error.Message, StringComparison.Ordinal);
        Assert.Equal(1, stream.Written.Count(b => b == (byte)'p'));
    }

    private static bool CanNormalise()
    {
        try
        {
            return "\uFB01".Normalize(NormalizationForm.FormKC) == "fi";
        }
        catch (PlatformNotSupportedException)
        {
            return false;
        }
    }

    private static Func<ScriptedSession, CancellationToken, Task> ScramServer(
        Func<string, string> serverFirst,
        Func<string, string, string>? serverFinal
    ) =>
        async (session, cancellationToken) =>
        {
            await session.ReadStartupAsync(cancellationToken);
            await session.SendAuthenticationAsync(
                10,
                Backend.Join(Backend.CString("SCRAM-SHA-256-PLUS"), Backend.CString("SCRAM-SHA-256"), [0]),
                cancellationToken
            );
            ReceivedMessage? initial = await session.ReadMessageAsync(cancellationToken);
            string clientFirstBare = ClientFirstBare(initial!.Value.Body);
            string first = serverFirst(clientFirstBare[(clientFirstBare.IndexOf(",r=", StringComparison.Ordinal) + 3)..]);
            await session.SendAuthenticationAsync(11, Bytes(first), cancellationToken);
            ReceivedMessage? final = await session.ReadMessageAsync(cancellationToken);
            if (final is null)
            {
                return;
            }

            string finalText = Ascii(final.Value.Body);
            string authMessage = $"{clientFirstBare},{first},{finalText[..finalText.IndexOf(",p=", StringComparison.Ordinal)]}";
            if (serverFinal is not null)
            {
                await session.SendAuthenticationAsync(12, Bytes(serverFinal(first, authMessage)), cancellationToken);
            }

            await session.SendAuthenticationOkAsync(cancellationToken);
            await session.ReadMessageAsync(cancellationToken);
        };

    // A server that knows the password: the RFC 5802 server signature, computed here rather than by the driver.
    private static string ServerSignature(string serverFirst, string authMessage) => SignatureFor(Password, authMessage);

    private static string SignatureFor(string password, string authMessage)
    {
        byte[] salted = Rfc2898DeriveBytes.Pbkdf2(
            Bytes(password),
            Convert.FromBase64String(Salt),
            4096,
            HashAlgorithmName.SHA256,
            32
        );
        byte[] serverKey = HMACSHA256.HashData(salted, Bytes("Server Key"));
        return "v=" + Convert.ToBase64String(HMACSHA256.HashData(serverKey, Bytes(authMessage)));
    }

    private static string ClientFirstBare(byte[] saslInitialResponse)
    {
        int end = Array.IndexOf(saslInitialResponse, (byte)0);
        Assert.Equal("SCRAM-SHA-256", Encoding.ASCII.GetString(saslInitialResponse, 0, end));
        int length = BinaryPrimitives.ReadInt32BigEndian(saslInitialResponse.AsSpan(end + 1));
        string clientFirst = Encoding.UTF8.GetString(saslInitialResponse, end + 5, length);
        Assert.StartsWith("n,,n=*,r=", clientFirst, StringComparison.Ordinal);
        return clientFirst[3..];
    }

    private static async Task<Outcome> RunAsync(
        Func<ScriptedSession, CancellationToken, Task> script,
        string password = Password,
        Action<PostgresSourceOptions>? configure = null
    )
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using ScriptedServer server = await ScriptedServer.StartAsync(script);
        Exception? error = null;
        var elapsed = TimeSpan.Zero;
        using (var client = new TcpClient())
        {
            await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
            NetworkStream stream = client.GetStream();
            PostgresSourceOptions options = Options("user", password);
            configure?.Invoke(options);
            using var reader = new MessageReader(stream, options.Limits);
            using var writer = new MessageWriter();
            writer.WriteStartupMessage([new("user", "user")]);
            await stream.WriteAsync(writer.Written, timeout.Token);
            writer.Clear();
            var clock = Stopwatch.StartNew();
            try
            {
                await Authenticator.RunAsync(reader, writer, stream, options, overTls: false, timeout.Token);
            }
            catch (Exception e)
            {
                error = e;
            }

            elapsed = clock.Elapsed;
        }

        await server.WhenScriptsCompleteAsync().WaitAsync(timeout.Token);
        return new Outcome(error, elapsed, Assert.Single(server.Sessions).Received);
    }

    private static async Task AuthenticateAsync(Stream stream, bool overTls, PostgresSourceOptions? options = null)
    {
        options ??= Options("user", Password);
        using var reader = new MessageReader(stream, options.Limits);
        using var writer = new MessageWriter();
        await Authenticator.RunAsync(reader, writer, stream, options, overTls, CancellationToken.None);
    }

    private static void AssertRefused(Outcome outcome, string expected)
    {
        var error = Assert.IsType<DatabaseConnectionException>(outcome.Error);
        Assert.Contains(expected, error.Message, StringComparison.Ordinal);
        Assert.False(error.IsTransient);
        Assert.DoesNotContain(Password, error.ToString(), StringComparison.Ordinal);
    }

    private static PostgresSourceOptions Options(string user, string? password) =>
        new()
        {
            Host = "127.0.0.1",
            Username = user,
            Password = password,
        };

    private static byte[] PasswordMessage(string password) => Backend.Message('p', Backend.CString(password));

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private static string Ascii(byte[] bytes) => Encoding.ASCII.GetString(bytes);

    private sealed class CapturingLogger : ISimpleLogger
    {
        private readonly ConcurrentQueue<(LogLevel Level, string Message)> _entries = new();

        public string CategoryName => "test";

        public IReadOnlyList<(LogLevel Level, string Message)> Entries => [.. _entries];

        public bool IsEnabled(LogLevel level) => true;

        public void Log(LogLevel level, string message, Exception? exception = null) => _entries.Enqueue((level, message));

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) => _entries.Enqueue((level, message));

        public void Log(LogEvent logEvent) => _entries.Enqueue((logEvent.Level, logEvent.RenderedMessage));
    }

    // Reads a fixed script; every write fails as a reset socket's would.
    private sealed class WriteFailingStream(byte[] data) : KeepingStream(data, fails: true);

    // Reads a fixed script and keeps the memory of the last write, not a copy of it; with fails every write fails.
    private class KeepingStream(byte[] data, bool fails) : Stream
    {
        private readonly ScriptedStream _reads = new(data);

        public ReadOnlyMemory<byte> Sent { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            _reads.ReadAsync(buffer, cancellationToken);

        public override int Read(byte[] buffer, int offset, int count) => _reads.Read(buffer, offset, count);

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Sent = buffer;
            return fails ? ValueTask.FromException(new IOException("Connection reset by peer")) : ValueTask.CompletedTask;
        }

        public override void Write(byte[] buffer, int offset, int count) => throw new IOException("Connection reset by peer");

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _reads.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    private sealed record Outcome(Exception? Error, TimeSpan Elapsed, IReadOnlyList<ReceivedMessage> Received);
}
