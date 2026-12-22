using System.Net;
using System.Net.Sockets;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;
using Darkraise.Data.Drivers.SqlServer.Protocol;
using Darkraise.Logging;
using Xunit;

namespace Darkraise.Tests.Data.Drivers.SqlServer;

public sealed class ServerErrorTests
{
    private const string Password = "s3cr3t-Pw";
    private const string Value = "v@lue-9";
    private const ushort DoneError = 0x0002;

    [Fact]
    public void SqlState_table()
    {
        SqlServerSourceOptions options = Options(1433);
        foreach (
            (int number, string sqlState) in new[]
            {
                (2627, "23000"),
                (2601, "23000"),
                (547, "23000"),
                (515, "23000"),
                (1205, "40001"),
                (3960, "40001"),
                (2628, "22001"),
                (8152, "22001"),
                (8115, "22003"),
                (512, "21000"),
                (245, "22018"),
                (8134, "22012"),
                (208, "42S02"),
                (207, "42S22"),
                (50000, "HY000"),
            }
        )
        {
            DatabaseServerException error = ServerErrors.ToException(Error(number, 16, "text"), options, null);
            Assert.Equal((number, sqlState), (error.ErrorNumber, error.SqlState));
        }

        Assert.Equal("FATAL", ServerErrors.ToException(Error(50000, 20, "text"), options, null).Severity);
        Assert.Equal("ERROR", ServerErrors.ToException(Error(50000, 16, "text"), options, null).Severity);
    }

    [Fact]
    public void Redaction()
    {
        const string duplicate =
            "Violation of PRIMARY KEY constraint 'PK_t'. Cannot insert duplicate key in object 'dbo.t'. The duplicate key value is (42).";
        SqlServerSourceOptions options = Options(1433);
        DatabaseServerException redacted = ServerErrors.ToException(
            new ErrorToken(2627, 1, 14, duplicate, "server", "p_insert", 3),
            options,
            null
        );
        Assert.Null(redacted.MessageText);
        Assert.Equal("SQL Server error 2627, class 14, state 1, SQLSTATE 23000, line 3, procedure p_insert", redacted.Message);
        Assert.Equal(
            "SQL Server error 2627, class 14, state 1, SQLSTATE 23000, line 3, procedure p_insert (statement 2 of the batch)",
            ServerErrors.ToException(new ErrorToken(2627, 1, 14, duplicate, "server", "p_insert", 3), options, 2).Message
        );
        Assert.Equal(
            "SQL Server error 2627, class 14, state 1, SQLSTATE 23000, line 1",
            ServerErrors.ToException(Error(2627, 14, duplicate), options, null).Message
        );

        foreach (int allowed in new[] { 208, 207, 2714, 3701, 4902, 1913, 547, 515, 1785, 1801, 3702, 8102 })
        {
            const string text = "Invalid object name 'dbo.nope'.";
            DatabaseServerException error = ServerErrors.ToException(Error(allowed, 16, text), options, null);
            Assert.Equal(text, error.MessageText);
            Assert.EndsWith(": " + text, error.Message, StringComparison.Ordinal);
        }

        foreach (int quoting in new[] { 102, 245, 2627, 2628, 8114, 156 })
        {
            DatabaseServerException error = ServerErrors.ToException(Error(quoting, 16, $"near '{Value}'"), options, null);
            Assert.Null(error.MessageText);
            Assert.DoesNotContain(Value, error.Message, StringComparison.Ordinal);
            Assert.False(ServerErrors.Allowlist.Contains(quoting), $"{quoting} is on the allowlist");
        }

        SqlServerSourceOptions detailed = Options(1433);
        detailed.IncludeErrorDetail = true;
        DatabaseServerException detail = ServerErrors.ToException(Error(2627, 14, duplicate), detailed, null);
        Assert.Equal(duplicate, detail.MessageText);
        Assert.EndsWith(": " + duplicate, detail.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Transience()
    {
        SqlServerSourceOptions options = Options(1433);
        foreach (int number in new[] { 1205, 3960, 1222 })
        {
            DatabaseServerException error = ServerErrors.ToException(Error(number, 13, "text"), options, null);
            Assert.True(error.IsTransient, $"{number} is not transient");
            Assert.False(error.OutcomeUnknown);

            // Outside a transaction, a statement of the same command that finished with a count may stand.
            DatabaseServerException after = ServerErrors.ToException(Error(number, 13, "text"), options, null, true);
            Assert.False(after.IsTransient);
            Assert.True(after.OutcomeUnknown);
        }

        foreach (int number in new[] { 2627, 547, 18456, 4060 })
        {
            Assert.False(ServerErrors.ToException(Error(number, 14, "text"), options, null).IsTransient);
        }

        foreach ((int number, bool transient) in new[] { (17142, true), (18401, true), (18456, false), (4060, false) })
        {
            DatabaseConnectionException refused = await RefusedLoginAsync(number);
            Assert.Equal(transient, refused.IsTransient);
            Assert.False(refused.OutcomeUnknown);
            DatabaseServerException inner = Assert.IsType<DatabaseServerException>(refused.InnerException);
            Assert.Equal((number, transient), (inner.ErrorNumber, inner.IsTransient));
        }

        DatabaseConnectionException closed = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
            await OpenAsync(Options(ClosedPort()))
        );
        Assert.True(closed.IsTransient);
        Assert.False(closed.OutcomeUnknown);

        // Class 20 and above: the server ends the session after the error, so the work may have run.
        await using (
            SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
                async (session, cancellation) =>
                {
                    await session.AcceptLoginAsync(cancellationToken: cancellation);
                    await session.ReadMessageAsync(cancellation);
                    await session.SendAsync(new TdsTokenBuilder().Error(21, 1, 20, "fatal").Done(DoneError, 0), cancellation);
                }
            )
        )
        {
            await using DatabaseConnection connection = await OpenAsync(Options(server.Port));
            DatabaseServerException fatal = await Assert.ThrowsAsync<DatabaseServerException>(() =>
                connection.CreateCommand("SELECT 1").ExecuteAsync(TestContext.Current.CancellationToken).AsTask()
            );
            Assert.Equal(("FATAL", true, false), (fatal.Severity, fatal.OutcomeUnknown, fatal.IsTransient));
            Assert.True(connection.IsBroken);
            await server.WhenScriptsCompleteAsync();
        }

        // A write that fails applies nothing; a connection that breaks after the write leaves the outcome unknown.
        await using (
            SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
                async (session, cancellation) =>
                {
                    await session.AcceptLoginAsync(cancellationToken: cancellation);
                }
            )
        )
        {
            SqlServerSourceOptions failing = Options(server.Port);
            bool fail = false;
            failing.WriteObserver = _ =>
            {
                if (fail)
                {
                    throw new IOException("Connection reset by peer.");
                }
            };
            await using DatabaseConnection connection = await OpenAsync(failing);
            fail = true;
            DatabaseConnectionException unsent = await Assert.ThrowsAsync<DatabaseConnectionException>(() =>
                connection.CreateCommand("SELECT 1").ExecuteAsync(TestContext.Current.CancellationToken).AsTask()
            );
            Assert.Equal((true, false), (unsent.IsTransient, unsent.OutcomeUnknown));
            Assert.True(connection.IsBroken);
        }

        await using (
            SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
                async (session, cancellation) =>
                {
                    await session.AcceptLoginAsync(cancellationToken: cancellation);
                    await session.ReadMessageAsync(cancellation);
                    await session.CloseAsync();
                }
            )
        )
        {
            await using DatabaseConnection connection = await OpenAsync(Options(server.Port));
            DatabaseConnectionException broken = await Assert.ThrowsAsync<DatabaseConnectionException>(() =>
                connection.CreateCommand("SELECT 1").ExecuteAsync(TestContext.Current.CancellationToken).AsTask()
            );
            Assert.Equal((false, true), (broken.IsTransient, broken.OutcomeUnknown));
            Assert.True(connection.IsBroken);
        }
    }

    [Fact]
    public async Task First_error_wins()
    {
        await using SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.AcceptLoginAsync(cancellationToken: cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(
                    new TdsTokenBuilder()
                        .Error(2627, 1, 14, "Violation of PRIMARY KEY constraint 'PK_t'.")
                        .Error(3621, 0, 0, "The statement has been terminated.")
                        .Done(DoneError, 0),
                    cancellation
                );
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(new TdsTokenBuilder().Done(0, 0), cancellation);
            }
        );
        await using DatabaseConnection connection = await OpenAsync(Options(server.Port));
        DatabaseServerException error = await Assert.ThrowsAsync<DatabaseServerException>(() =>
            connection.CreateCommand("INSERT INTO t VALUES (1)").ExecuteAsync(TestContext.Current.CancellationToken).AsTask()
        );
        Assert.Equal((2627, "23000"), (error.ErrorNumber, error.SqlState));
        Assert.False(connection.IsBroken);
        Assert.Equal(0, await connection.CreateCommand("SELECT 1").ExecuteAsync(TestContext.Current.CancellationToken));
        await server.WhenScriptsCompleteAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Info_dropped(bool detail)
    {
        await using SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.AcceptLoginAsync(cancellationToken: cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(new TdsTokenBuilder().Info(0, 1, 0, $"printed {Value}").Done(0, 0), cancellation);
            }
        );
        var log = new RecordingLogger();
        SqlServerSourceOptions options = Options(server.Port, log);
        options.IncludeErrorDetail = detail;
        await using (DatabaseConnection connection = await OpenAsync(options))
        {
            Assert.Equal(0, await connection.CreateCommand("PRINT 'x'").ExecuteAsync(TestContext.Current.CancellationToken));
        }

        await server.WhenScriptsCompleteAsync();
        if (detail)
        {
            Assert.Contains(
                log.Entries,
                entry => entry.Level == LogLevel.Debug && entry.Text.Contains($"printed {Value}", StringComparison.Ordinal)
            );
        }
        else
        {
            Assert.DoesNotContain(log.Entries, entry => entry.Text.Contains(Value, StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task No_secrets_logged()
    {
        var log = new RecordingLogger();
        var texts = new List<string>();

        // A refused login whose server text quotes the password, and a port nothing listens on.
        await using (
            SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
                async (session, cancellation) =>
                {
                    await session.ReadMessageAsync(cancellation);
                    await session.SendPreLoginAnswerAsync(EncryptionOption.On, cancellationToken: cancellation);
                    await session.StartTlsAsync(cancellation);
                    await session.ReadMessageAsync(cancellation);
                    await session.SendAsync(
                        new TdsTokenBuilder()
                            .Error(18456, 1, 14, $"Login failed for user 'user' (password {Password}).")
                            .Done(DoneError, 0),
                        cancellation
                    );
                }
            )
        )
        {
            texts.Add(
                Text(
                    await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await OpenAsync(Options(server.Port, log)))
                )
            );
        }

        texts.Add(
            Text(await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await OpenAsync(Options(ClosedPort(), log))))
        );

        // A string that does not parse, and the options' own text.
        texts.Add(
            Text(
                Assert.ThrowsAny<ArgumentException>(() =>
                    SqlServerSourceOptions.Parse($"Data Source=h;Password={Password};Packet Size={Password}")
                )
            )
        );
        texts.Add(
            Text(
                Assert.ThrowsAny<ArgumentException>(() =>
                    SqlServerSourceOptions.Parse($"Data Source=h;PWD={Password};Nope={Value}")
                )
            )
        );
        texts.Add(Options(1433, log).ToString());

        // A failed parameterized command whose server text quotes its parameter, at debug level.
        (DatabaseServerException duplicate, List<string> lines) = await DuplicateAsync(logParameters: false, detail: false);
        texts.Add(Text(duplicate));
        texts.AddRange(lines);
        Assert.Contains(lines, line => line.Contains("@p0 nvarchar(4000)", StringComparison.Ordinal));

        texts.AddRange(log.Entries.Select(entry => entry.Text));
        Assert.NotEmpty(log.Entries);
        foreach (string text in texts)
        {
            Assert.DoesNotContain(Password, text, StringComparison.Ordinal);
            Assert.DoesNotContain(Value, text, StringComparison.Ordinal);
        }

        // The two switches let each through, and only where they apply.
        (DatabaseServerException quiet, List<string> logged) = await DuplicateAsync(logParameters: true, detail: false);
        Assert.Contains(logged, line => line.Contains($"@p0 nvarchar(4000)='{Value}'", StringComparison.Ordinal));
        Assert.DoesNotContain(Value, Text(quiet), StringComparison.Ordinal);
        (DatabaseServerException detailed, List<string> unlogged) = await DuplicateAsync(logParameters: false, detail: true);
        Assert.Contains(Value, detailed.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(unlogged, line => line.Contains(Value, StringComparison.Ordinal));
        foreach (string line in logged.Concat(unlogged))
        {
            Assert.DoesNotContain(Password, line, StringComparison.Ordinal);
        }
    }

    private static async Task<(DatabaseServerException, List<string>)> DuplicateAsync(bool logParameters, bool detail)
    {
        await using SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.AcceptLoginAsync(cancellationToken: cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(
                    new TdsTokenBuilder()
                        .Error(
                            2627,
                            1,
                            14,
                            $"Cannot insert duplicate key in object 'dbo.t'. The duplicate key value is ({Value})."
                        )
                        .Error(3621, 0, 0, "The statement has been terminated.")
                        .Done(DoneError, 0),
                    cancellation
                );
            }
        );
        var log = new RecordingLogger();
        SqlServerSourceOptions options = Options(server.Port, log);
        options.LogParameters = logParameters;
        options.IncludeErrorDetail = detail;
        DatabaseServerException error;
        await using (DatabaseConnection connection = await OpenAsync(options))
        {
            DatabaseCommand command = connection.CreateCommand("INSERT INTO t (v) VALUES (@p0)");
            command.Parameters.Add(Value);
            error = await Assert.ThrowsAsync<DatabaseServerException>(() =>
                command.ExecuteAsync(TestContext.Current.CancellationToken).AsTask()
            );
        }

        await server.WhenScriptsCompleteAsync();
        return (error, log.Entries.Select(entry => entry.Text).ToList());
    }

    private static async Task<DatabaseConnectionException> RefusedLoginAsync(int number)
    {
        await using SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendPreLoginAnswerAsync(EncryptionOption.On, cancellationToken: cancellation);
                await session.StartTlsAsync(cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(new TdsTokenBuilder().Error(number, 1, 14, "refused").Done(DoneError, 0), cancellation);
            }
        );
        DatabaseConnectionException refused = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
            await OpenAsync(Options(server.Port))
        );
        await server.WhenScriptsCompleteAsync();
        return refused;
    }

    private static ErrorToken Error(int number, byte @class, string message) => new(number, 1, @class, message, "server", "", 1);

    private static string Text(Exception exception) => exception.ToString() + exception.Message;

    private static int ClosedPort()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)socket.LocalEndPoint!).Port;
    }

    private static SqlServerSourceOptions Options(int port, ISimpleLogger? log = null) =>
        new()
        {
            DataSource = $"127.0.0.1,{port}",
            UserId = "user",
            Password = Password,
            InitialCatalog = "darkraise",
            RootCertificate = SqlServerScriptedServer.RootPath,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            Pooling = false,
            Logger = log,
        };

    private static async Task<DatabaseConnection> OpenAsync(SqlServerSourceOptions options)
    {
        await using var source = new SqlServerSource(options);
        return await source.OpenConnectionAsync(TestContext.Current.CancellationToken);
    }

    private sealed class RecordingLogger : ISimpleLogger
    {
        public List<(LogLevel Level, string Text)> Entries { get; } = [];

        public string CategoryName => "sqlserver";

        public bool IsEnabled(LogLevel level) => true;

        public void Log(LogLevel level, string message, Exception? exception = null)
        {
            lock (Entries)
            {
                Entries.Add((level, exception is null ? message : $"{message} {exception}"));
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
