using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;
using Darkraise.Data.Drivers.Postgres.Protocol;
using Darkraise.Logging;

namespace Darkraise.Tests.Data.Drivers.Postgres;

public sealed class ServerErrorTests
{
    private const string Secret = "S3cr3t";
    private const string Password = "S3cr3t-password";

    [Theory]
    [InlineData("25P04", "25P04 (transaction_timeout)")]
    [InlineData("2203G", "2203G (sql_json_item_cannot_be_cast_to_target_type)")]
    [InlineData("428C9", "428C9 (generated_always)")]
    [InlineData("55P04", "55P04 (unsafe_new_enum_value_usage)")]
    [InlineData("2203Z", "2203Z (data_exception class)")]
    [InlineData("9Z123", "9Z123 (unknown condition)")]
    public void Current_codes_have_condition_names(string code, string expected) =>
        Assert.Equal(expected, ServerErrors.Condition(code));

    [Fact]
    public void Message_holds_codes_and_names_only_by_default()
    {
        ErrorFields fields = Fields(
            ('S', "ERROR"),
            ('V', "ERROR"),
            ('C', "22P02"),
            ('M', $"invalid input syntax for type integer: \"{Secret}\""),
            ('D', $"detail {Secret}"),
            ('H', $"hint {Secret}"),
            ('s', "public"),
            ('t', "orders"),
            ('c', "id"),
            ('n', "orders_pk")
        );

        DatabaseServerException redacted = ServerErrors.ToException(fields, new PostgresSourceOptions(), statementIndex: null);
        foreach (
            string expected in new[] { "22P02", "invalid_text_representation", "ERROR", "public", "orders", "id", "orders_pk" }
        )
        {
            Assert.Contains(expected, redacted.Message, StringComparison.Ordinal);
        }

        Assert.DoesNotContain(Secret, redacted.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, redacted.ToString(), StringComparison.Ordinal);
        Assert.Equal("22P02", redacted.SqlState);
        Assert.Null(redacted.ErrorNumber);
        Assert.Null(redacted.MessageText);
        Assert.Null(redacted.Detail);
        Assert.Null(redacted.Hint);
        Assert.Equal(
            ("public", "orders", "id", "orders_pk"),
            (redacted.SchemaName, redacted.TableName, redacted.ColumnName, redacted.ConstraintName)
        );
        Assert.Null(redacted.StatementIndex);

        DatabaseServerException detailed = ServerErrors.ToException(
            fields,
            new PostgresSourceOptions { IncludeErrorDetail = true },
            statementIndex: null
        );
        Assert.Equal($"invalid input syntax for type integer: \"{Secret}\"", detailed.MessageText);
        Assert.Equal($"detail {Secret}", detailed.Detail);
        Assert.Equal($"hint {Secret}", detailed.Hint);
        Assert.Contains(Secret, detailed.Message, StringComparison.Ordinal);

        DatabaseServerException missing = ServerErrors.ToException(
            Fields(('S', "ERROR"), ('V', "ERROR"), ('C', "42P01"), ('M', "relation \"orders\" does not exist"), ('P', "15")),
            new PostgresSourceOptions(),
            statementIndex: 2
        );
        Assert.Equal("relation \"orders\" does not exist", missing.MessageText);
        Assert.Contains("undefined_table", missing.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("does not exist", missing.Message, StringComparison.Ordinal);
        Assert.Equal(15, missing.Position);
        Assert.Equal(2, missing.StatementIndex);

        DatabaseServerException unknown = ServerErrors.ToException(
            Fields(('S', "ERROR"), ('C', "ZZ999"), ('M', "m")),
            new PostgresSourceOptions(),
            statementIndex: null
        );
        Assert.Contains("ZZ999", unknown.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("40001", "ERROR", true, false)]
    [InlineData("40P01", "ERROR", true, false)]
    [InlineData("23505", "ERROR", false, false)]
    [InlineData("57P01", "FATAL", false, true)]
    [InlineData("XX000", "PANIC", false, true)]
    public void Transient_codes(string code, string severity, bool transient, bool outcomeUnknown)
    {
        DatabaseServerException error = ServerErrors.ToException(
            Fields(('S', severity), ('V', severity), ('C', code), ('M', "m")),
            new PostgresSourceOptions(),
            statementIndex: null
        );

        Assert.Equal(transient, error.IsTransient);
        Assert.Equal(outcomeUnknown, error.OutcomeUnknown);
    }

    [Fact]
    public void Severity_comes_from_the_unlocalised_field()
    {
        Assert.Equal(
            "ERROR",
            ServerErrors
                .ToException(
                    Fields(('S', "FEHLER"), ('V', "ERROR"), ('C', "42P01"), ('M', "m")),
                    new PostgresSourceOptions(),
                    null
                )
                .Severity
        );
        Assert.Equal(
            "FEHLER",
            ServerErrors
                .ToException(Fields(('S', "FEHLER"), ('C', "42P01"), ('M', "m")), new PostgresSourceOptions(), null)
                .Severity
        );
        Assert.False(
            ServerErrors
                .ToException(
                    Fields(('S', "FATAL"), ('V', "ERROR"), ('C', "42P01"), ('M', "m")),
                    new PostgresSourceOptions(),
                    null
                )
                .OutcomeUnknown
        );
    }

    [Fact]
    public async Task A_connect_error_is_redacted_inside_and_out()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.ReadStartupAsync(cancellation);
                await session.SendErrorAsync(
                    new Dictionary<char, string>
                    {
                        ['S'] = "FATAL",
                        ['V'] = "FATAL",
                        ['C'] = "28P01",
                        ['M'] = "password authentication failed for user \"user\"",
                        ['D'] = $"detail {Secret}",
                    },
                    cancellation
                );
                await session.CloseAsync();
            }
        );

        await using var source = new PostgresSource(Options(server.Port));
        var error = await Assert.ThrowsAsync<DatabaseConnectionException>(() =>
            source.OpenConnectionAsync(timeout.Token).AsTask()
        );
        await server.WhenScriptsCompleteAsync().WaitAsync(timeout.Token);

        Assert.False(error.IsTransient);
        Assert.Contains("28P01", error.Message, StringComparison.Ordinal);
        Assert.Contains("invalid_password", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, error.Message, StringComparison.Ordinal);
        var inner = Assert.IsType<DatabaseServerException>(error.InnerException);
        Assert.Null(inner.Detail);
        Assert.False(inner.OutcomeUnknown);
        Assert.DoesNotContain(Secret, inner.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Fatal_after_write_is_outcome_unknown()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await HandshakeAsync(session, cancellation);
                await ReadCommandAsync(session, cancellation);
                await session.SendErrorAsync(
                    new Dictionary<char, string>
                    {
                        ['S'] = "FATAL",
                        ['V'] = "FATAL",
                        ['C'] = "57P01",
                        ['M'] = "terminating connection due to administrator command",
                    },
                    cancellation
                );
                await session.CloseAsync();
            }
        );

        await using var source = new PostgresSource(Options(server.Port));
        var connection = (PostgresConnection)await source.OpenConnectionAsync(timeout.Token);
        await using (connection)
        {
            var error = await Assert.ThrowsAsync<DatabaseServerException>(() =>
                connection.CreateCommand("UPDATE t SET v = 1").ExecuteAsync(timeout.Token).AsTask()
            );
            Assert.Equal("57P01", error.SqlState);
            Assert.True(error.OutcomeUnknown);
            Assert.False(error.IsTransient);
            Assert.True(connection.IsBroken);
            await Assert.ThrowsAsync<DatabaseConnectionException>(() =>
                connection.CreateCommand("SELECT 1").ExecuteAsync(timeout.Token).AsTask()
            );
        }

        await server.WhenScriptsCompleteAsync().WaitAsync(timeout.Token);
    }

    [Fact]
    public async Task Socket_break_flags()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await using (
            ScriptedServer afterWrite = await ScriptedServer.StartAsync(
                async (session, cancellation) =>
                {
                    await HandshakeAsync(session, cancellation);
                    await ReadCommandAsync(session, cancellation);
                    await session.AbortAsync();
                }
            )
        )
        {
            await using var source = new PostgresSource(Options(afterWrite.Port));
            DatabaseConnection connection = await source.OpenConnectionAsync(timeout.Token);
            await using (connection)
            {
                var error = await Assert.ThrowsAsync<DatabaseConnectionException>(() =>
                    connection.CreateCommand("UPDATE t SET v = 1").ExecuteAsync(timeout.Token).AsTask()
                );
                Assert.True(error.OutcomeUnknown);
                Assert.False(error.IsTransient);
            }

            await afterWrite.WhenScriptsCompleteAsync().WaitAsync(timeout.Token);
        }

        await using (
            ScriptedServer duringWrite = await ScriptedServer.StartAsync(
                async (session, cancellation) =>
                {
                    await HandshakeAsync(session, cancellation);
                    byte[] first = new byte[1];
                    await session.Stream.ReadExactlyAsync(first, cancellation);
                    await session.AbortAsync();
                },
                new ScriptedServerOptions { ReceiveBufferSize = 4096 }
            )
        )
        {
            await using var source = new PostgresSource(Options(duringWrite.Port));
            DatabaseConnection connection = await source.OpenConnectionAsync(timeout.Token);
            await using (connection)
            {
                DatabaseCommand command = connection.CreateCommand("INSERT INTO t VALUES ($1)");
                command.Parameters.Add(new string('x', 4 * 1024 * 1024));
                var error = await Assert.ThrowsAsync<DatabaseConnectionException>(() =>
                    command.ExecuteAsync(timeout.Token).AsTask()
                );
                Assert.True(error.IsTransient);
                Assert.False(error.OutcomeUnknown);
            }

            await duringWrite.WhenScriptsCompleteAsync().WaitAsync(timeout.Token);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Server_text_in_messages_is_escaped_and_capped(bool connect)
    {
        string severity = "SEV\r\n" + new string('s', 9_995);
        string table = new string('t', 300);
        string text = "m\r\n\u2028\u202E" + new string('m', 9_995);
        string detail = "d\r\n\u2028\u202E" + new string('d', 9_995);
        ErrorFields fields = Fields(
            ('S', severity),
            ('C', "23505"),
            ('M', text),
            ('D', detail),
            ('t', table),
            ('n', "c\r\nforged")
        );
        var options = new PostgresSourceOptions { IncludeErrorDetail = true };

        DatabaseServerException error;
        if (connect)
        {
            DatabaseConnectionException refused = ServerErrors.ConnectFailure(fields, options);
            AssertNoLineBreakOrBidi(refused.Message);
            error = Assert.IsType<DatabaseServerException>(refused.InnerException);
        }
        else
        {
            error = ServerErrors.ToException(fields, options, statementIndex: null);
        }

        string message = error.Message;
        AssertNoLineBreakOrBidi(message);
        Assert.Contains($@"severity SEV\r\n{new string('s', 27)}…(+9968 chars)", message, StringComparison.Ordinal);
        Assert.Contains($"table {new string('t', 128)}…(+172 chars)", message, StringComparison.Ordinal);
        Assert.Contains(@"constraint c\r\nforged", message, StringComparison.Ordinal);
        Assert.Contains($@" m\r\n\u2028\u202E{new string('m', 4_091)}…(+5904 chars)", message, StringComparison.Ordinal);
        Assert.Contains($@" Detail: d\r\n\u2028\u202E{new string('d', 4_091)}…(+5904 chars)", message, StringComparison.Ordinal);

        Assert.Equal(severity, error.Severity);
        Assert.Equal(table, error.TableName);
        Assert.Equal("c\r\nforged", error.ConstraintName);
        Assert.Equal(text, error.MessageText);
        Assert.Equal(detail, error.Detail);
    }

    [Fact]
    public async Task Getter_failures_escape_the_column_name()
    {
        string name = "a\r\nb" + new string('x', 200);
        byte[] answer = Backend.Join(
            Backend.Message('1'),
            Backend.Message('2'),
            Backend.Message('T', [Backend.Int16(2), Backend.Column(name, 23, 4), Backend.Column(name, 23, 4)]),
            Backend.Message('D', [Backend.Int16(2), Backend.Int32(4), Backend.Int32(70000), Backend.Int32(-1)]),
            Backend.Message('C', Backend.CString("SELECT 1")),
            Backend.Message('Z', [(byte)'I'])
        );
        await using PostgresConnection connection = PostgresConnection.ForStream(new ScriptedStream(answer), Options(5432));
        await using RowReader reader = await connection.CreateCommand("SELECT a, b FROM t").ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());

        string escaped = $@"Column a\r\nb{new string('x', 124)}…(+76 chars) ";
        foreach (
            InvalidCastException failure in new[]
            {
                Assert.Throws<InvalidCastException>(() => reader.GetInt32(1)),
                Assert.Throws<InvalidCastException>(() => reader.GetString(0)),
                Assert.Throws<InvalidCastException>(() => reader.GetInt16(0)),
            }
        )
        {
            Assert.StartsWith(escaped, failure.Message, StringComparison.Ordinal);
            AssertNoLineBreakOrBidi(failure.Message);
        }
    }

    public static TheoryData<string, string> MalformedCodes()
    {
        var data = new TheoryData<string, string>();
        foreach (string phase in new[] { "startup", "command", "reset", "simple query", "notice" })
        {
            foreach (string code in new[] { "4", "42P0\n", "abcde", new string('x', 40) })
            {
                data.Add(phase, code);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(MalformedCodes))]
    public async Task A_malformed_sqlstate_is_a_protocol_error_that_breaks_the_connection(string phase, string code)
    {
        string shown =
            code == "42P0\n" ? @"42P0\n"
            : code.Length > 16 ? new string('x', 16) + "…(+24 chars)"
            : code;
        byte[] error = Backend.Message('E', Backend.Fields(('S', "ERROR"), ('V', "ERROR"), ('C', code), ('M', "m")));
        DatabaseProtocolException failure;
        if (phase == "startup")
        {
            await using ScriptedServer server = await ScriptedServer.StartAsync(
                async (session, cancellation) =>
                {
                    await session.ReadStartupAsync(cancellation);
                    await session.SendRawAsync(error, cancellation);
                    await session.ReadMessageAsync(cancellation);
                }
            );
            await using var source = new PostgresSource(Options(server.Port));
            failure = await Assert.ThrowsAsync<DatabaseProtocolException>(() => source.OpenConnectionAsync().AsTask());
        }
        else
        {
            byte[] answer = phase switch
            {
                "command" => Backend.Join(Backend.Message('1'), Backend.Message('2'), error, Ready('I')),
                "reset" => Backend.Join(Selected(), Ready('I'), error, Ready('I')),
                "simple query" => Backend.Join(
                    Backend.Message('1'),
                    Backend.Message('2'),
                    Backend.Message('C', Backend.CString("BEGIN")),
                    Selected(),
                    Ready('T'),
                    error,
                    Ready('I')
                ),
                _ => Backend.Join(
                    Backend.Message('1'),
                    Backend.Message('2'),
                    Backend.Message('T', [Backend.Int16(1), Backend.Column("a", 23, 4)]),
                    IntRow(1),
                    Backend.Message('N', Backend.Fields(('S', "WARNING"), ('V', "WARNING"), ('C', code), ('M', "m"))),
                    IntRow(2),
                    Backend.Message('C', Backend.CString("SELECT 2")),
                    Ready('I')
                ),
            };
            await using PostgresConnection connection = PostgresConnection.ForStream(new ScriptedStream(answer), Options(5432));
            failure = phase switch
            {
                "command" => await Assert.ThrowsAsync<DatabaseProtocolException>(() =>
                    connection.CreateCommand("SELECT 1").ExecuteAsync().AsTask()
                ),
                "reset" => await ResetThenFailAsync(connection),
                "simple query" => await RollbackThenFailAsync(connection),
                _ => await ReadThenFailAsync(connection),
            };
            Assert.True(connection.IsBroken);
        }

        Assert.Contains($"SQLSTATE '{shown}'", failure.Message, StringComparison.Ordinal);
        AssertNoLineBreakOrBidi(failure.Message);
    }

    [Fact]
    public async Task An_unknown_v_severity_is_an_ordinary_server_error()
    {
        byte[] Answer(string severity) =>
            Backend.Join(
                Backend.Message('1'),
                Backend.Message('2'),
                Backend.Message('E', Backend.Fields(('S', severity), ('V', "BOGUS"), ('C', "42601"), ('M', "m"))),
                Ready('I')
            );

        await using (
            PostgresConnection connection = PostgresConnection.ForStream(new ScriptedStream(Answer("ERROR")), Options(5432))
        )
        {
            DatabaseServerException error = await Assert.ThrowsAsync<DatabaseServerException>(() =>
                connection.CreateCommand("SELECT 1").ExecuteAsync().AsTask()
            );
            Assert.Equal("42601", error.SqlState);
            Assert.False(connection.IsBroken);
        }

        await using (
            PostgresConnection connection = PostgresConnection.ForStream(new ScriptedStream(Answer("FATAL")), Options(5432))
        )
        {
            await Assert.ThrowsAsync<DatabaseServerException>(() => connection.CreateCommand("SELECT 1").ExecuteAsync().AsTask());
            Assert.True(connection.IsBroken);
        }
    }

    [Fact]
    public async Task A_malformed_notice_breaks_the_connection_without_a_logger()
    {
        byte[] answer = Backend.Join(
            Backend.Message('1'),
            Backend.Message('2'),
            Backend.Message('T', [Backend.Int16(1), Backend.Column("a", 23, 4)]),
            IntRow(1),
            Backend.Message('N', Backend.Join(Backend.CString("SWARNING"), Backend.CString("C01000"))),
            IntRow(2),
            Backend.Message('C', Backend.CString("SELECT 2")),
            Ready('I')
        );
        PostgresSourceOptions options = Options(5432);
        Assert.Null(options.Logger);
        await using PostgresConnection connection = PostgresConnection.ForStream(new ScriptedStream(answer), options);

        DatabaseProtocolException failure = await ReadThenFailAsync(connection);

        Assert.Contains("terminator", failure.Message, StringComparison.Ordinal);
        Assert.True(connection.IsBroken);
    }

    [Fact]
    public async Task The_notice_line_escapes_its_severity()
    {
        var logger = new CapturingLogger();
        PostgresSourceOptions options = Options(5432);
        options.Logger = logger;
        byte[] answer = Backend.Join(
            Backend.Message('1'),
            Backend.Message('2'),
            Backend.Message('n'),
            Backend.Message('N', Backend.Fields(('S', "WARN\r\nforged"), ('C', "01000"), ('M', "m"))),
            Backend.Message('C', Backend.CString("SELECT 0")),
            Ready('I')
        );
        await using PostgresConnection connection = PostgresConnection.ForStream(new ScriptedStream(answer), options);

        await connection.CreateCommand("SELECT 1").ExecuteAsync();

        LogLine notice = Assert.Single(logger.Lines, l => l.Text.Contains("notice", StringComparison.Ordinal));
        Assert.Contains(@"WARN\r\nforged 01000 (", notice.Text, StringComparison.Ordinal);
        AssertNoLineBreakOrBidi(notice.Text);
    }

    private static async Task<DatabaseProtocolException> ResetThenFailAsync(PostgresConnection connection)
    {
        await connection.CreateCommand("SELECT 1").ExecuteAsync();
        Assert.True(await connection.ReturnToIdleAsync());
        return await Assert.ThrowsAsync<DatabaseProtocolException>(() =>
            connection.CreateCommand("SELECT 1").ExecuteAsync().AsTask()
        );
    }

    private static async Task<DatabaseProtocolException> RollbackThenFailAsync(PostgresConnection connection)
    {
        DatabaseTransaction transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.Unspecified);
        await connection.CreateCommand("SELECT 1").ExecuteAsync();
        return await Assert.ThrowsAsync<DatabaseProtocolException>(() => transaction.RollbackAsync().AsTask());
    }

    private static async Task<DatabaseProtocolException> ReadThenFailAsync(PostgresConnection connection)
    {
        await using RowReader reader = await connection.CreateCommand("SELECT a FROM t").ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return await Assert.ThrowsAsync<DatabaseProtocolException>(() => reader.ReadAsync().AsTask());
    }

    private static byte[] Selected() =>
        Backend.Join(
            Backend.Message('1'),
            Backend.Message('2'),
            Backend.Message('n'),
            Backend.Message('C', Backend.CString("SELECT 0"))
        );

    private static byte[] IntRow(int value) => Backend.Message('D', [Backend.Int16(1), Backend.Int32(4), Backend.Int32(value)]);

    private static byte[] Ready(char status) => Backend.Message('Z', [(byte)status]);

    [Fact]
    public void Logged_values_and_sql_cannot_forge_lines()
    {
        var logger = new CapturingLogger();
        PostgresSourceOptions options = Options(5432);
        options.Logger = logger;
        options.LogParameters = true;
        var parameters = new PostgresParameterWriter(new DatabaseLimits());
        parameters.Add("x'\r\n2026-12-01 [ERR] forged\u2028\u202E");
        parameters.Add(new string('v', 10_000));

        DriverLog.Executing(options, "SELECT $1,\n$2", parameters);
        DriverLog.Executing(options, new string('s', 5_000), new PostgresParameterWriter(new DatabaseLimits()));

        Assert.Equal(2, logger.Lines.Count);
        string text = Assert.Single(logger.Lines, l => l.Text.Contains("SELECT $1", StringComparison.Ordinal)).Text;
        foreach (char raw in "\r\n\u2028\u202E")
        {
            Assert.DoesNotContain(raw, text);
        }

        Assert.Contains(@"SELECT $1,\n$2", text, StringComparison.Ordinal);
        Assert.Contains(@"$1='x''\r\n2026-12-01 [ERR] forged\u2028\u202E'", text, StringComparison.Ordinal);
        Assert.Contains($"$2='{new string('v', 256)}'…(+9744 chars)", text, StringComparison.Ordinal);
        Assert.DoesNotContain(new string('v', 257), text, StringComparison.Ordinal);

        string sql = Assert.Single(logger.Lines, l => l.Text.Contains("sss", StringComparison.Ordinal)).Text;
        Assert.EndsWith($": {new string('s', 4_096)}…(+904 chars)", sql, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Logs_carry_no_secret()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        int sessions = 0;
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                if (Interlocked.Increment(ref sessions) == 2)
                {
                    await session.ReadStartupAsync(cancellation);
                    await session.SendErrorAsync(
                        new Dictionary<char, string>
                        {
                            ['S'] = "FATAL",
                            ['V'] = "FATAL",
                            ['C'] = "28P01",
                            ['M'] = $"password {Password} authentication failed",
                            ['D'] = $"detail {Secret}",
                        },
                        cancellation
                    );
                    await session.CloseAsync();
                    return;
                }

                await HandshakeAsync(session, cancellation);
                await ReadCommandAsync(session, cancellation);
                await session.SendRawAsync(
                    Backend.Join(
                        Backend.Message('1'),
                        Backend.Message('2'),
                        Backend.Message('n'),
                        Backend.Message(
                            'N',
                            Backend.Fields(('S', "WARNUNG"), ('V', "WARNING"), ('C', "01000"), ('M', $"notice {Secret}"))
                        ),
                        Backend.Message('C', Backend.CString("SELECT 0")),
                        Backend.Message('Z', [(byte)'I'])
                    ),
                    cancellation
                );
                await ReadCommandAsync(session, cancellation);
                await session.SendRawAsync(
                    Backend.Join(
                        Backend.Message(
                            'E',
                            Backend.Fields(
                                ('S', "ERROR"),
                                ('V', "ERROR"),
                                ('C', "22P02"),
                                ('M', $"invalid input syntax for type json: \"{Secret}\""),
                                ('D', $"Token \"{Secret}\" is invalid.")
                            )
                        ),
                        Backend.Message('Z', [(byte)'I'])
                    ),
                    cancellation
                );
                await session.ReadMessageAsync(cancellation);
            }
        );

        var quiet = new CapturingLogger();
        PostgresSourceOptions options = Options(server.Port);
        options.Logger = quiet;
        await using (var source = new PostgresSource(options))
        {
            await RunCommandsAsync(source, timeout.Token);
            await Assert.ThrowsAsync<DatabaseConnectionException>(() => source.OpenConnectionAsync(timeout.Token).AsTask());
        }

        var verbose = new CapturingLogger();
        PostgresSourceOptions logged = Options(server.Port);
        logged.Logger = verbose;
        logged.LogParameters = true;
        await using (var source = new PostgresSource(logged))
        {
            await RunCommandsAsync(source, timeout.Token);
        }

        await server.WhenScriptsCompleteAsync().WaitAsync(timeout.Token);

        Assert.NotEmpty(quiet.Lines);
        Assert.All(quiet.Lines, line => Assert.DoesNotContain(Secret, line.Text, StringComparison.Ordinal));
        Assert.Contains(quiet.Lines, l => l.Level == LogLevel.Debug && l.Text.Contains("Opened", StringComparison.Ordinal));
        Assert.Contains(
            quiet.Lines,
            l => l.Level == LogLevel.Debug && l.Text.Contains("SELECT $1::text", StringComparison.Ordinal)
        );
        Assert.Contains(
            quiet.Lines,
            l =>
                l.Level == LogLevel.Debug
                && l.Text.Contains("WARNING", StringComparison.Ordinal)
                && l.Text.Contains("01000", StringComparison.Ordinal)
        );
        Assert.Contains(quiet.Lines, l => l.Level == LogLevel.Warning && l.Text.Contains("28P01", StringComparison.Ordinal));
        Assert.Contains(quiet.Lines, l => l.Level == LogLevel.Debug && l.Text.Contains("Closed", StringComparison.Ordinal));
        Assert.All(quiet.Lines, line => Assert.Contains("127.0.0.1", line.Text, StringComparison.Ordinal));

        LogLine parameters = Assert.Single(
            verbose.Lines,
            l => l.Level == LogLevel.Debug && l.Text.Contains("SELECT $1::text", StringComparison.Ordinal)
        );
        Assert.Contains($"$1='{Secret}'", parameters.Text, StringComparison.Ordinal);
        Assert.All(verbose.Lines, line => Assert.DoesNotContain(Password, line.Text, StringComparison.Ordinal));
    }

    private static async Task RunCommandsAsync(PostgresSource source, CancellationToken cancellation)
    {
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellation);
        await using (connection)
        {
            DatabaseCommand command = connection.CreateCommand("SELECT $1::text");
            command.Parameters.Add(Secret);
            await command.ExecuteAsync(cancellation);
            DatabaseCommand failing = connection.CreateCommand("SELECT $1::jsonb");
            failing.Parameters.Add("{" + Secret);
            await Assert.ThrowsAsync<DatabaseServerException>(() => failing.ExecuteAsync(cancellation).AsTask());
        }
    }

    private static async Task HandshakeAsync(ScriptedSession session, CancellationToken cancellation)
    {
        await session.ReadStartupAsync(cancellation);
        await session.SendAuthenticationOkAsync(cancellation);
        await session.SendReadyForQueryAsync((byte)'I', cancellation);
    }

    // Parse, Bind, Describe, Execute and Sync.
    private static async Task ReadCommandAsync(ScriptedSession session, CancellationToken cancellation)
    {
        while ((await session.ReadMessageAsync(cancellation))?.Type is not ((byte)'S' or null)) { }
    }

    private static void AssertNoLineBreakOrBidi(string text)
    {
        foreach (char c in text)
        {
            Assert.False(
                c
                    is '\r'
                        or '\n'
                        or (char)0x2028
                        or (char)0x2029
                        or (>= (char)0x202A and <= (char)0x202E)
                        or (>= (char)0x2066 and <= (char)0x2069),
                $"U+{(int)c:X4} in: {text}"
            );
        }
    }

    private static ErrorFields Fields(params (char Code, string Value)[] fields) =>
        ErrorFields.Parse(Backend.Fields(fields), "ErrorResponse");

    private static PostgresSourceOptions Options(int port) =>
        new()
        {
            Host = "127.0.0.1",
            Port = port,
            Database = "db",
            Username = "user",
            Password = Password,
            SslMode = PostgresSslMode.Disable,
            // These tests inspect the connection itself, which only an unpooled source hands out.
            Pooling = false,
        };

    private readonly record struct LogLine(LogLevel Level, string Text);

    private sealed class CapturingLogger : ISimpleLogger
    {
        private readonly List<LogLine> _lines = [];

        public string CategoryName => "test";

        public IReadOnlyList<LogLine> Lines
        {
            get
            {
                lock (_lines)
                {
                    return [.. _lines];
                }
            }
        }

        public bool IsEnabled(LogLevel level) => true;

        public void Log(LogLevel level, string message, Exception? exception = null) => Add(level, message, exception);

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) => Add(level, message + string.Join(",", properties.Select(p => p.ToString())), exception);

        public void Log(LogEvent logEvent) => Add(logEvent.Level, logEvent.RenderedMessage, logEvent.Exception);

        private void Add(LogLevel level, string message, Exception? exception)
        {
            lock (_lines)
            {
                _lines.Add(new LogLine(level, exception is null ? message : $"{message} {exception}"));
            }
        }
    }
}
