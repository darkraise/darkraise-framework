using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;
using Darkraise.Data.Drivers.MySql.Protocol;
using Darkraise.Logging;
using Xunit;
using static Darkraise.Tests.Data.Drivers.MySql.MySqlScriptedStream;

namespace Darkraise.Tests.Data.Drivers.MySql;

public sealed class ServerErrorTests
{
    private const string Password = "S3cr3t-errors";
    private const string Value = "p4ss-v4lue";

    [Fact]
    public void Redacts_outside_the_allowlist()
    {
        const string duplicate = "Duplicate entry 'v@x' for key 'u'";
        const string missing = "Table 'darkraise.nope' doesn't exist";
        MySqlSourceOptions options = Options();

        DatabaseServerException redacted = ServerErrors.ToException(Error(1062, "23000", duplicate), options, null);
        Assert.Equal((1062, "23000", "ERROR"), (redacted.ErrorNumber, redacted.SqlState, redacted.Severity));
        Assert.Null(redacted.MessageText);
        Assert.Equal("1062 ER_DUP_ENTRY 23000", redacted.Message);
        Assert.Equal(
            "1062 ER_DUP_ENTRY 23000 (statement 2 of the batch)",
            ServerErrors.ToException(Error(1062, "23000", duplicate), options, 2).Message
        );
        Assert.Equal("9999 HY000", ServerErrors.ToException(Error(9999, "HY000", duplicate), options, null).Message);

        DatabaseServerException allowed = ServerErrors.ToException(Error(1146, "42S02", missing), options, null);
        Assert.Equal(missing, allowed.MessageText);
        Assert.Equal($"1146 ER_NO_SUCH_TABLE 42S02: {missing}", allowed.Message);

        MySqlSourceOptions detailed = Options();
        detailed.IncludeErrorDetail = true;
        DatabaseServerException detail = ServerErrors.ToException(Error(1062, "23000", duplicate), detailed, null);
        Assert.Equal(duplicate, detail.MessageText);
        Assert.Equal($"1062 ER_DUP_ENTRY 23000: {duplicate}", detail.Message);

        Assert.Equal(
            [1046, 1048, 1049, 1050, 1051, 1054, 1060, 1061, 1091, 1146, 1205, 1213, 1305, 1364, 1451, 1452],
            ErrorCodes.Allowlist.Order()
        );
        foreach (int quoting in new[] { 1064, 1062, 1366, 1292, 3819 })
        {
            Assert.False(ErrorCodes.Allowlist.Contains(quoting), $"{quoting} is on the allowlist");
        }

        Assert.Equal(
            ["ER_PARSE_ERROR", "ER_QUERY_INTERRUPTED", "ER_CHECK_CONSTRAINT_VIOLATED", "ER_CLIENT_INTERACTION_TIMEOUT"],
            new[] { 1064, 1317, 3819, 4031 }.Select(ErrorCodes.SymbolOf)
        );
    }

    [Theory]
    [InlineData("1213", true, false)]
    [InlineData("1205", true, false)]
    [InlineData("1045", false, false)]
    [InlineData("1049", false, false)]
    [InlineData("1053", false, true)]
    [InlineData("4031", false, true)]
    [InlineData("broken after the write", false, true)]
    [InlineData("broken while writing", true, false)]
    public async Task Transient_and_outcome_flags(string cause, bool transient, bool outcomeUnknown)
    {
        DatabaseException failure;
        MySqlConnection connection;
        if (int.TryParse(cause, out int number))
        {
            connection = MySqlConnection.ForStream(
                new MySqlScriptedStream(Join(PrepareAnswer(1, parameters: 0), Packet(1, ErrPayload(number, "refused")))),
                Options()
            );
            failure = await Assert.ThrowsAsync<DatabaseServerException>(() =>
                connection.CreateCommand("DO 1").ExecuteAsync().AsTask()
            );
            Assert.Equal(number, ((DatabaseServerException)failure).ErrorNumber);

            // Before the session setup completes no command was sent: only 1040 and 1053 clear by themselves.
            DatabaseConnectionException atConnect = ServerErrors.ConnectFailure(Error(number, "HY000", "refused"), Options());
            Assert.Equal(number == 1053, atConnect.IsTransient);
            Assert.False(atConnect.OutcomeUnknown);
        }
        else
        {
            Stream stream =
                cause == "broken after the write"
                    ? new MySqlScriptedStream(PrepareAnswer(1, parameters: 0))
                    : new FailingWriteStream(PrepareAnswer(1, parameters: 0), failingWrite: 2);
            connection = MySqlConnection.ForStream(stream, Options());
            failure = await Assert.ThrowsAsync<DatabaseConnectionException>(() =>
                connection.CreateCommand("DO 1").ExecuteAsync().AsTask()
            );
        }

        await using (connection)
        {
            Assert.Equal(transient, failure.IsTransient);
            Assert.Equal(outcomeUnknown, failure.OutcomeUnknown);
            // An unknown outcome means the server ended the session or the socket broke: the connection is not reused.
            Assert.Equal(outcomeUnknown || cause.StartsWith("broken", StringComparison.Ordinal), connection.IsBroken);
        }
    }

    [Fact]
    public async Task Nothing_leaks_a_secret()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var log = new RecordingLogger();
        var texts = new List<string>();

        // A refused login whose server text quotes the password, and a port nothing listens on.
        await using (
            MySqlScriptedServer server = await MySqlScriptedServer.StartAsync(
                async (session, cancellation) =>
                {
                    await session.SendHandshakeAsync(cancellationToken: cancellation);
                    await session.ReadPacketAsync(cancellation);
                    await session.SendErrAsync(1045, "28000", $"Access denied (using password {Password})", cancellation);
                }
            )
        )
        {
            texts.Add(Text(await OpenFailureAsync(Options(server.Port, log), timeout.Token)));
        }

        texts.Add(Text(await OpenFailureAsync(Options(ClosedPort(), log), timeout.Token)));

        // A string that does not parse, and the options' own text.
        texts.Add(
            Text(Assert.ThrowsAny<ArgumentException>(() => MySqlSourceOptions.Parse($"Server=h;Pwd={Password};Port={Password}")))
        );
        texts.Add(
            Text(
                Assert.ThrowsAny<ArgumentException>(() =>
                    MySqlSourceOptions.Parse($"Server=h;Password={Password};Nope={Password}")
                )
            )
        );
        texts.Add(Options(server: 3306, log).ToString());

        // A failed command whose server text quotes its parameter, at debug level.
        (DatabaseServerException duplicate, List<string> lines) = await DuplicateAsync(logParameters: false, detail: false);
        texts.Add(Text(duplicate));
        texts.AddRange(lines);
        Assert.Contains(lines, line => line.Contains("1 parameters; Log Parameters shows them", StringComparison.Ordinal));

        // The §3.6 messages: a value that is not a GUID, and parameters MySQL cannot hold.
        await using (
            MySqlConnection connection = MySqlConnection.ForStream(
                new MySqlScriptedStream(TextRow(Value)),
                Options(log: log, forceText: true)
            )
        )
        {
            await using RowReader reader = await connection.CreateCommand("SELECT v").ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            texts.Add(Text(Assert.Throws<InvalidCastException>(() => reader.GetGuid(0))));
        }

        var parameters = new MySqlParameterWriter(Options());
        texts.Add(Text(Assert.Throws<ArgumentException>(() => parameters.Add(TimeSpan.FromDays(40)))));
        texts.Add(
            Text(Assert.Throws<ArgumentException>(() => parameters.Add(new DateTime(2026, 12, 9, 0, 0, 0, DateTimeKind.Local))))
        );

        texts.AddRange(log.Lines);
        Assert.NotEmpty(log.Lines);
        foreach (string text in texts)
        {
            Assert.DoesNotContain(Password, text, StringComparison.Ordinal);
            Assert.DoesNotContain(Value, text, StringComparison.Ordinal);
        }

        // The two switches let each through, and only where they apply.
        (DatabaseServerException quiet, List<string> logged) = await DuplicateAsync(logParameters: true, detail: false);
        Assert.Contains(logged, line => line.Contains($"'{Value}'", StringComparison.Ordinal));
        Assert.DoesNotContain(Value, Text(quiet), StringComparison.Ordinal);
        (DatabaseServerException detailed, List<string> unlogged) = await DuplicateAsync(logParameters: false, detail: true);
        Assert.Contains(Value, detailed.Message, StringComparison.Ordinal);
        Assert.Equal($"Duplicate entry '{Value}' for key 'u'", detailed.MessageText);
        Assert.DoesNotContain(unlogged, line => line.Contains(Value, StringComparison.Ordinal));
    }

    private static async Task<(DatabaseServerException, List<string>)> DuplicateAsync(bool logParameters, bool detail)
    {
        var log = new RecordingLogger();
        MySqlSourceOptions options = Options(log: log);
        options.LogParameters = logParameters;
        options.IncludeErrorDetail = detail;
        await using MySqlConnection connection = MySqlConnection.ForStream(
            new MySqlScriptedStream(
                Join(
                    PrepareAnswer(1, parameters: 1),
                    Packet(1, ErrPayload(1062, $"Duplicate entry '{Value}' for key 'u'", "23000"))
                )
            ),
            options
        );
        DatabaseCommand command = connection.CreateCommand("INSERT INTO t (v) VALUES (?)");
        command.Parameters.Add(Value);
        DatabaseServerException error = await Assert.ThrowsAsync<DatabaseServerException>(() => command.ExecuteAsync().AsTask());
        return (error, log.Lines);
    }

    private static async Task<DatabaseConnectionException> OpenFailureAsync(MySqlSourceOptions options, CancellationToken token)
    {
        await using var source = new MySqlSource(options);
        return await Assert.ThrowsAsync<DatabaseConnectionException>(async () => await source.OpenConnectionAsync(token));
    }

    private static string Text(Exception exception) => exception.ToString() + exception.Message;

    private static int ClosedPort()
    {
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        return ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static MySqlSourceOptions Options(int server = 3306, ISimpleLogger? log = null, bool forceText = false) =>
        new()
        {
            Server = "127.0.0.1",
            Port = server,
            UserId = "u",
            Password = Password,
            SslMode = MySqlSslMode.None,
            AllowPublicKeyRetrieval = true,
            Pooling = false,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            Logger = log,
            ForceTextProtocolForTest = forceText,
        };

    private static ErrPacket Error(int number, string sqlState, string message) =>
        ErrPacket.Parse(ErrPayload(number, message, sqlState));

    private static byte[] ErrPayload(int number, string message, string sqlState = "HY000") =>
        Join([0xFF], UInt16((ushort)number), Encoding.ASCII.GetBytes("#" + sqlState), Encoding.UTF8.GetBytes(message));

    // The answer to COM_STMT_PREPARE with no columns: PREPARE_OK, then a definition per parameter.
    private static byte[] PrepareAnswer(uint statementId, int parameters)
    {
        var parts = new List<byte[]>
        {
            Packet(1, [0], UInt32(statementId), UInt16(0), UInt16((ushort)parameters), [0], UInt16(0)),
        };
        for (int i = 0; i < parameters; i++)
        {
            parts.Add(Packet((byte)(2 + i), Column("?")));
        }

        return Join([.. parts]);
    }

    // A text result set of one VAR_STRING column and one row.
    private static byte[] TextRow(string value) =>
        Join(
            Packet(1, LengthEncoded(1)),
            Packet(2, Column("v")),
            Packet(3, LengthEncoded(value)),
            Packet(4, [0xFE, 0, 0, 0x02, 0, 0, 0])
        );

    private static byte[] Column(string name) =>
        Join(
            LengthEncoded("def"),
            LengthEncoded("darkraise_test"),
            LengthEncoded("t"),
            LengthEncoded("t"),
            LengthEncoded(name),
            LengthEncoded(name),
            [0x0C],
            UInt16(255),
            UInt32(1024),
            [253],
            UInt16(0),
            [0],
            [0, 0]
        );

    // A scripted stream whose n-th write fails, as a socket reset in the middle of a send does.
    private sealed class FailingWriteStream(byte[] data, int failingWrite) : Stream
    {
        private readonly MySqlScriptedStream _inner = new(data);
        private int _writes;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            _inner.ReadAsync(buffer, cancellationToken);

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            ++_writes == failingWrite
                ? ValueTask.FromException(new IOException("Connection reset by peer."))
                : ValueTask.CompletedTask;

        public override void Flush() { }

        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();
    }

    private sealed class RecordingLogger : ISimpleLogger
    {
        public List<string> Lines { get; } = [];

        public string CategoryName => "mysql";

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
