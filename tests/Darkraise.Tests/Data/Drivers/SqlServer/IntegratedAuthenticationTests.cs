using System.Buffers.Binary;
using System.ComponentModel;
using System.Net;
using System.Net.Security;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;
using Darkraise.Data.Drivers.SqlServer.Authentication;
using Darkraise.Data.Drivers.SqlServer.Protocol;
using Darkraise.Logging;
using Xunit;

namespace Darkraise.Tests.Data.Drivers.SqlServer;

public sealed class IntegratedAuthenticationTests
{
    private static readonly byte[] FirstToken = [0x4E, 0x54, 0x4C, 0x4D, 0x01, 0xC3];
    private static readonly byte[] Challenge1 = [0xA1, 0xB2, 0xC3, 0xD4, 0xE5, 0xF6];
    private static readonly byte[] Answer1 = [0x5A, 0x6B, 0x7C, 0x8D];
    private static readonly byte[] Challenge2 = [0x9E, 0xAF, 0xB0, 0xC1];
    private static readonly byte[] Answer2 = [0x3D, 0x4E];

    [Fact]
    public async Task Token_exchange()
    {
        ReadOnlyMemory<byte> login = default;
        var answers = new List<ScriptedMessage>();
        await using SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendPreLoginAnswerAsync(EncryptionOption.On, cancellationToken: cancellation);
                await session.StartTlsAsync(cancellation);
                login = (await session.ReadMessageAsync(cancellation)).Payload;
                await session.SendAsync(new TdsTokenBuilder().Sspi(Challenge1), cancellation);
                answers.Add(await session.ReadMessageAsync(cancellation));
                await session.SendAsync(new TdsTokenBuilder().Sspi(Challenge2), cancellation);
                answers.Add(await session.ReadMessageAsync(cancellation));
                await session.SendAsync(SqlServerScriptedSession.LoginAnswer(), cancellation);
                await session.AnswerSessionCheckAsync(cancellationToken: cancellation);
            }
        );
        var authenticator = new ScriptedAuthenticator(
            (FirstToken, NegotiateAuthenticationStatusCode.ContinueNeeded),
            (Answer1, NegotiateAuthenticationStatusCode.ContinueNeeded),
            (Answer2, NegotiateAuthenticationStatusCode.Completed)
        );
        var spns = new List<string>();
        SqlServerSourceOptions options = Options(server.Port);
        options.AuthenticatorFactory = spn =>
        {
            spns.Add(spn);
            return authenticator;
        };

        await using (var source = new SqlServerSource(options))
        {
            DatabaseConnection connection = await source.OpenConnectionAsync(TestContext.Current.CancellationToken);
            await connection.DisposeAsync();
        }

        await server.WhenScriptsCompleteAsync();
        ReadOnlySpan<byte> request = login.Span;
        Assert.Equal(Login7.IntegratedSecurityOn, request[25] & Login7.IntegratedSecurityOn);
        Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(request[42..]));
        Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(request[46..]));
        Assert.Equal(FirstToken, LoginBytes(request, 78).ToArray());

        Assert.Equal([PacketType.Sspi, PacketType.Sspi], answers.Select(a => a.Type));
        Assert.Equal(Answer1, answers[0].Payload.ToArray());
        Assert.Equal(Answer2, answers[1].Payload.ToArray());
        Assert.Equal(
            [Array.Empty<byte>(), Challenge1, Challenge2],
            authenticator.ServerTokens.Select(t => t.ToArray()).ToArray()
        );
        Assert.True(authenticator.Disposed);
        string host = (await Dns.GetHostEntryAsync("127.0.0.1", TestContext.Current.CancellationToken)).HostName;
        Assert.Equal([$"MSSQLSvc/{host}:{server.Port}"], spns);
    }

    // SQL Server sends its final SPNEGO token and then LOGINACK without waiting for an answer.
    [Fact]
    public async Task Final_token_without_answer()
    {
        var types = new List<byte>();
        await using SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendPreLoginAnswerAsync(EncryptionOption.On, cancellationToken: cancellation);
                await session.StartTlsAsync(cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(new TdsTokenBuilder().Sspi(Challenge1), cancellation);
                types.Add((await session.ReadMessageAsync(cancellation)).Type);
                await session.SendAsync(new TdsTokenBuilder().Sspi(Challenge2), cancellation);
                await session.SendAsync(SqlServerScriptedSession.LoginAnswer(), cancellation);
                types.Add((await session.ReadMessageAsync(cancellation)).Type);
                session.PacketSize = 8000;
                await session.SendAsync(
                    new TdsTokenBuilder()
                        .ColMetadata(new ColumnSpec("", TdsTokenBuilder.Types.IntN, 4))
                        .Row(SqlServerScriptedSession.DefaultOptions)
                        .Done(0x0010, 1),
                    cancellation
                );
            }
        );
        var authenticator = new ScriptedAuthenticator(
            (FirstToken, NegotiateAuthenticationStatusCode.ContinueNeeded),
            (Answer1, NegotiateAuthenticationStatusCode.ContinueNeeded),
            ([], NegotiateAuthenticationStatusCode.Completed)
        );
        SqlServerSourceOptions options = Options(server.Port);
        options.AuthenticatorFactory = _ => authenticator;

        await using (var source = new SqlServerSource(options))
        {
            DatabaseConnection connection = await source.OpenConnectionAsync(TestContext.Current.CancellationToken);
            await connection.DisposeAsync();
        }

        await server.WhenScriptsCompleteAsync();
        Assert.Equal([PacketType.Sspi, PacketType.SqlBatch], types);
        Assert.Equal(3, authenticator.ServerTokens.Count);
    }

    [Fact]
    public async Task Failure_status()
    {
        await using SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendPreLoginAnswerAsync(EncryptionOption.On, cancellationToken: cancellation);
                await session.StartTlsAsync(cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(new TdsTokenBuilder().Sspi(Challenge1), cancellation);
            }
        );
        var authenticator = new ScriptedAuthenticator(
            (FirstToken, NegotiateAuthenticationStatusCode.ContinueNeeded),
            (Answer1, NegotiateAuthenticationStatusCode.UnknownCredentials)
        );
        var log = new RecordingLogger();
        SqlServerSourceOptions options = Options(server.Port);
        options.Pooling = true;
        options.Logger = log;
        options.AuthenticatorFactory = _ => authenticator;

        DatabaseConnectionException failed;
        await using (var source = new SqlServerSource(options))
        {
            failed = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
                await source.OpenConnectionAsync(TestContext.Current.CancellationToken)
            );
        }

        await server.WhenScriptsCompleteAsync();
        Assert.Contains("UnknownCredentials", failed.Message, StringComparison.Ordinal);
        Assert.Contains("Integrated Security", failed.Message, StringComparison.Ordinal);
        Assert.False(failed.IsTransient);
        Assert.True(authenticator.Disposed);

        string[] texts = [.. log.Lines, failed.ToString()];
        foreach (byte[] token in new[] { FirstToken, Challenge1, Answer1 })
        {
            foreach (
                string form in new[]
                {
                    Convert.ToBase64String(token),
                    Convert.ToHexString(token),
                    Convert.ToHexStringLower(token),
                    BitConverter.ToString(token),
                }
            )
            {
                Assert.DoesNotContain(texts, text => text.Contains(form, StringComparison.OrdinalIgnoreCase));
            }
        }
    }

    // The Negotiate package throws for a missing library or a call on a finished context: the failure is the driver's
    // DatabaseConnectionException naming only the exception type.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Package_exceptions_wrapped(bool onChallenge)
    {
        await using SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendPreLoginAnswerAsync(EncryptionOption.On, cancellationToken: cancellation);
                await session.StartTlsAsync(cancellation);
                if (onChallenge)
                {
                    await session.ReadMessageAsync(cancellation);
                    await session.SendAsync(new TdsTokenBuilder().Sspi(Challenge1), cancellation);
                }
            }
        );
        SqlServerSourceOptions options = Options(server.Port);
        options.AuthenticatorFactory = onChallenge
            ? _ => new ThrowingAuthenticator()
            : _ => throw new Win32Exception(5, "the Negotiate library is missing");

        DatabaseConnectionException failed;
        await using (var source = new SqlServerSource(options))
        {
            failed = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
                await source.OpenConnectionAsync(TestContext.Current.CancellationToken)
            );
        }

        await server.WhenScriptsCompleteAsync();
        Assert.Contains(
            onChallenge ? nameof(InvalidOperationException) : nameof(Win32Exception),
            failed.Message,
            StringComparison.Ordinal
        );
        Assert.Contains("Integrated Security", failed.Message, StringComparison.Ordinal);
        Assert.False(failed.IsTransient);
    }

    [Fact]
    public async Task Sspi_not_ending_its_message()
    {
        await using SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendPreLoginAnswerAsync(EncryptionOption.On, cancellationToken: cancellation);
                await session.StartTlsAsync(cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(new TdsTokenBuilder().Sspi(Challenge1).Done(0, 0), cancellation);
            }
        );
        var authenticator = new ScriptedAuthenticator(
            (FirstToken, NegotiateAuthenticationStatusCode.ContinueNeeded),
            (Answer1, NegotiateAuthenticationStatusCode.ContinueNeeded)
        );
        SqlServerSourceOptions options = Options(server.Port);
        options.AuthenticatorFactory = _ => authenticator;

        await using var source = new SqlServerSource(options);
        DatabaseConnectionException failed = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
            await source.OpenConnectionAsync(TestContext.Current.CancellationToken)
        );
        await server.WhenScriptsCompleteAsync();
        Assert.IsType<DatabaseProtocolException>(failed.InnerException);
        Assert.Contains("SSPI", failed.Message, StringComparison.Ordinal);
        Assert.Single(authenticator.ServerTokens);
    }

    [Fact]
    public async Task Long_first_token()
    {
        byte[] token = new byte[70_000];
        for (int i = 0; i < token.Length; i++)
        {
            token[i] = (byte)(i * 7);
        }

        ReadOnlyMemory<byte> login = default;
        await using SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendPreLoginAnswerAsync(EncryptionOption.On, cancellationToken: cancellation);
                await session.StartTlsAsync(cancellation);
                login = (await session.ReadMessageAsync(cancellation)).Payload;
                await session.SendAsync(SqlServerScriptedSession.LoginAnswer(), cancellation);
                await session.AnswerSessionCheckAsync(cancellationToken: cancellation);
            }
        );
        SqlServerSourceOptions options = Options(server.Port);
        options.AuthenticatorFactory = _ => new ScriptedAuthenticator((token, NegotiateAuthenticationStatusCode.Completed));

        await using (var source = new SqlServerSource(options))
        {
            DatabaseConnection connection = await source.OpenConnectionAsync(TestContext.Current.CancellationToken);
            await connection.DisposeAsync();
        }

        await server.WhenScriptsCompleteAsync();
        ReadOnlySpan<byte> request = login.Span;
        Assert.Equal(request.Length, BinaryPrimitives.ReadInt32LittleEndian(request));
        int sspiAt = BinaryPrimitives.ReadUInt16LittleEndian(request[78..]);
        Assert.Equal(0xFFFF, BinaryPrimitives.ReadUInt16LittleEndian(request[80..]));
        Assert.Equal(token.Length, BinaryPrimitives.ReadInt32LittleEndian(request[90..]));
        Assert.Equal(token, request.Slice(sspiAt, token.Length).ToArray());
        int extension = BinaryPrimitives.ReadUInt16LittleEndian(request[56..]);
        int features = BinaryPrimitives.ReadInt32LittleEndian(request[extension..]);
        Assert.Equal(sspiAt + token.Length, features);
        Assert.Equal<byte>([0x0A, 0, 0, 0, 0, 0xFF], request[features..].ToArray());
    }

    [Fact]
    public async Task Spn()
    {
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        string loopback = (await Dns.GetHostEntryAsync("127.0.0.1", cancellation)).HostName;
        string machine = (await Dns.GetHostEntryAsync(Dns.GetHostName(), cancellation)).HostName;

        Assert.Equal($"MSSQLSvc/{loopback}:1433", await SpnAsync("127.0.0.1", null));
        Assert.Equal($"MSSQLSvc/{loopback}:14330", await SpnAsync("127.0.0.1,14330", null));
        foreach (string local in new[] { ".", "(local)", "localhost", "LOCALHOST,1433" })
        {
            Assert.Equal($"MSSQLSvc/{machine}:1433", await SpnAsync(local, null));
        }

        Assert.Equal("MSSQLSvc/db.example.test:1500", await SpnAsync("127.0.0.1", "MSSQLSvc/db.example.test:1500"));
    }

    [Fact]
    public async Task User_with_integrated_throws()
    {
        // Port 1 has no listener: an attempt to connect would surface as a DatabaseConnectionException instead.
        ArgumentException parsed = Assert.Throws<ArgumentException>(() =>
            new SqlServerSource("Data Source=127.0.0.1,1;Integrated Security=true;User ID=u")
        );
        Assert.Contains("Integrated Security", parsed.Message, StringComparison.Ordinal);

        var options = new SqlServerSourceOptions
        {
            DataSource = "127.0.0.1,1",
            IntegratedSecurity = true,
            UserId = "u",
            Pooling = false,
            AuthenticatorFactory = _ => throw new InvalidOperationException("no authenticator may be created"),
        };
        Assert.Throws<ArgumentException>(() => new SqlServerSource(options));
        await Task.CompletedTask;
    }

    private static async Task<string> SpnAsync(string dataSource, string? serverSpn)
    {
        var options = new SqlServerSourceOptions
        {
            DataSource = dataSource,
            IntegratedSecurity = true,
            ServerSpn = serverSpn,
        };
        return await ServicePrincipalName.ForAsync(options, options.Address, TestContext.Current.CancellationToken);
    }

    private static SqlServerSourceOptions Options(int port) =>
        new()
        {
            DataSource = $"127.0.0.1,{port}",
            IntegratedSecurity = true,
            InitialCatalog = "darkraise",
            RootCertificate = SqlServerScriptedServer.RootPath,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            Pooling = false,
        };

    private static ReadOnlySpan<byte> LoginBytes(ReadOnlySpan<byte> login, int entry) =>
        login.Slice(
            BinaryPrimitives.ReadUInt16LittleEndian(login[entry..]),
            BinaryPrimitives.ReadUInt16LittleEndian(login[(entry + 2)..])
        );

    // Answers each call with the next scripted token and status, recording the server tokens it was given.
    private sealed class ScriptedAuthenticator(params (byte[] Token, NegotiateAuthenticationStatusCode Status)[] steps)
        : IIntegratedAuthenticator
    {
        private int _next;

        public List<ReadOnlyMemory<byte>> ServerTokens { get; } = [];

        public bool Disposed { get; private set; }

        public ReadOnlyMemory<byte> Next(ReadOnlySpan<byte> serverToken, out NegotiateAuthenticationStatusCode status)
        {
            ServerTokens.Add(serverToken.ToArray());
            (byte[] token, status) = steps[_next++];
            return token;
        }

        public void Dispose() => Disposed = true;
    }

    // Returns its first token, then throws as a finished Negotiate context does.
    private sealed class ThrowingAuthenticator : IIntegratedAuthenticator
    {
        private bool _started;

        public ReadOnlyMemory<byte> Next(ReadOnlySpan<byte> serverToken, out NegotiateAuthenticationStatusCode status)
        {
            if (_started)
            {
                throw new InvalidOperationException("the context already completed");
            }

            _started = true;
            status = NegotiateAuthenticationStatusCode.ContinueNeeded;
            return FirstToken;
        }

        public void Dispose() { }
    }

    private sealed class RecordingLogger : ISimpleLogger
    {
        public List<string> Lines { get; } = [];

        public string CategoryName => "sqlserver";

        public bool IsEnabled(LogLevel level) => true;

        public void Log(LogLevel level, string message, Exception? exception = null)
        {
            lock (Lines)
            {
                Lines.Add(exception is null ? message : $"{message} {exception}");
            }
        }

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) => Log(level, message, exception);

        public void Log(LogEvent logEvent) => Log(logEvent.Level, logEvent.RenderedMessage, logEvent.Exception);
    }
}
