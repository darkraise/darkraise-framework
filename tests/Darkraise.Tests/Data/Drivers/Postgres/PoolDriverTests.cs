using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;
using Darkraise.Logging;

namespace Darkraise.Tests.Data.Drivers.Postgres;

public sealed class PoolDriverTests
{
    private const string Reset =
        "SET SESSION AUTHORIZATION DEFAULT; RESET ALL; CLOSE ALL; UNLISTEN *; SELECT pg_advisory_unlock_all(); DISCARD SEQUENCES; DISCARD TEMP";

    private const int CancelCode = 80877102;
    private const int Int4 = 23;
    private static readonly byte[] Key = [1, 2, 3, 4];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reset_is_pipelined_before_the_next_command(bool noResetOnClose)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            (session, cancellation) => ServeAsync(session, new Server(), cancellation)
        );
        var writes = new ConcurrentQueue<byte[]>();
        PostgresSourceOptions options = Options(server.Port);
        options.NoResetOnClose = noResetOnClose;
        options.WriteObserver = bytes => writes.Enqueue(bytes.ToArray());

        await using var source = new PostgresSource(options);
        await using (DatabaseConnection first = await source.OpenConnectionAsync(timeout.Token))
        {
            Assert.Equal(1, await ValueAsync(first, "SELECT 1", timeout.Token));
            // The second execution prepares the statement (Auto Prepare Min Usages 2).
            Assert.Equal(1, await ValueAsync(first, "SELECT 1", timeout.Token));
        }

        writes.Clear();
        await using (DatabaseConnection second = await source.OpenConnectionAsync(timeout.Token))
        {
            Assert.Equal(1, await ValueAsync(second, "SELECT 1", timeout.Token));
        }

        Assert.Single(server.Sessions);
        List<(byte Type, byte[] Body)> sent = Messages(Assert.Single(writes));
        if (!noResetOnClose)
        {
            Assert.Equal((byte)'Q', sent[0].Type);
            Assert.Equal(Reset, Encoding.UTF8.GetString(sent[0].Body.AsSpan(0, sent[0].Body.Length - 1)));
            sent.RemoveAt(0);
        }

        // The statement prepared before the return is still prepared: bound by name, never parsed again.
        Assert.Equal([(byte)'B', (byte)'E', (byte)'S'], sent.Select(m => m.Type));
        Assert.StartsWith("\0_", Encoding.UTF8.GetString(sent[0].Body), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Command_of_an_earlier_rent_is_refused(bool batch)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            (session, cancellation) => ServeAsync(session, new Server(), cancellation)
        );
        var writes = new ConcurrentQueue<byte[]>();
        PostgresSourceOptions options = Options(server.Port);
        options.WriteObserver = bytes => writes.Enqueue(bytes.ToArray());

        await using var source = new PostgresSource(options);
        Func<Task>[] stale;
        await using (DatabaseConnection first = await source.OpenConnectionAsync(timeout.Token))
        {
            stale = Executions(first, batch, timeout.Token);
        }

        await using DatabaseConnection second = await source.OpenConnectionAsync(timeout.Token);
        writes.Clear();
        foreach (Func<Task> execute in stale)
        {
            await Assert.ThrowsAsync<ObjectDisposedException>(execute);
        }

        Assert.Empty(writes);
        Assert.Equal(1, await ValueAsync(second, "SELECT 1", timeout.Token));
        Assert.Single(server.Sessions);
    }

    private static Func<Task>[] Executions(DatabaseConnection connection, bool batch, CancellationToken cancellationToken)
    {
        if (batch)
        {
            DatabaseBatch statements = connection.CreateBatch();
            statements.Add("SELECT 1");
            return
            [
                () => statements.ExecuteAsync(cancellationToken).AsTask(),
                () => statements.ExecuteReaderAsync(cancellationToken).AsTask(),
            ];
        }

        DatabaseCommand command = connection.CreateCommand("SELECT 1");
        return
        [
            () => command.ExecuteAsync(cancellationToken).AsTask(),
            () => command.ExecuteReaderAsync(cancellationToken).AsTask(),
        ];
    }

    [Fact]
    public async Task Pooling_false_opens_per_rent()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var closed = new ConcurrentQueue<bool>();
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await ServeAsync(session, new Server(), cancellation);
                closed.Enqueue(await session.ReadMessageAsync(cancellation) is null);
            }
        );
        PostgresSourceOptions options = Options(server.Port);
        options.Pooling = false;

        await using (var source = new PostgresSource(options))
        {
            for (int i = 0; i < 2; i++)
            {
                await using DatabaseConnection connection = await source.OpenConnectionAsync(timeout.Token);
                Assert.Equal(1, await ValueAsync(connection, "SELECT 1", timeout.Token));
            }
        }

        await server.WhenScriptsCompleteAsync().WaitAsync(timeout.Token);
        Assert.Equal(2, server.Sessions.Count);
        Assert.All(server.Sessions, session => Assert.Equal((byte)'X', session.Received[^1].Type));
        Assert.Equal([true, true], closed);
    }

    [Fact]
    public async Task A_failed_reset_breaks_the_connection()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var logger = new CapturingLogger();
        var state = new Server { Query = sql => sql == Reset ? Backend.Join(Error("XX000"), Ready('I')) : Done("SET") };
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            (session, cancellation) => ServeAsync(session, state, cancellation)
        );
        PostgresSourceOptions options = Options(server.Port);
        options.Logger = logger;

        await using var source = new PostgresSource(options);
        await using (DatabaseConnection first = await source.OpenConnectionAsync(timeout.Token))
        {
            Assert.Equal(1, await ValueAsync(first, "SELECT 1", timeout.Token));
        }

        await using (DatabaseConnection second = await source.OpenConnectionAsync(timeout.Token))
        {
            DatabaseConnectionException failure = await Assert.ThrowsAsync<DatabaseConnectionException>(() =>
                ValueAsync(second, "SELECT 1", timeout.Token)
            );
            Assert.True(failure.OutcomeUnknown);
            Assert.False(failure.IsTransient);
            Assert.Equal("XX000", Assert.IsType<DatabaseServerException>(failure.InnerException).SqlState);
        }

        // The broken connection was evicted, not handed out: the next rent opens a second one.
        await using (DatabaseConnection third = await source.OpenConnectionAsync(timeout.Token))
        {
            Assert.Equal(2, server.Sessions.Count);
        }

        Assert.Contains(logger.Lines, line => line.StartsWith("Evicted a pooled connection", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_fatal_ending_an_undisposed_reader_is_logged_when_its_connection_closes()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var logger = new CapturingLogger();
        var state = new Server
        {
            Execute = async (sql, session, cancellation) =>
            {
                if (sql != "SELECT many")
                {
                    return true;
                }

                await session.SendRawAsync(Backend.Join(Row(1), Done("SELECT 1"), Fatal("57P01")), cancellation);
                return false;
            },
        };
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            (session, cancellation) => ServeAsync(session, state, cancellation)
        );
        PostgresSourceOptions options = Options(server.Port);
        options.Pooling = false;
        options.Logger = logger;
        await using var source = new PostgresSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(timeout.Token);
        RowReader reader = await connection.CreateCommand("SELECT many").ExecuteReaderAsync(timeout.Token);
        while (await reader.ReadAsync(timeout.Token)) { }

        await connection.DisposeAsync();

        Assert.Equal(
            [
                "The statements' implicit transaction was rolled back when the reader was disposed with its connection: 57P01 (admin_shutdown).",
            ],
            logger.Entries.Where(e => e.Level == LogLevel.Warning).Select(e => e.Message)
        );
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_undisposed_fully_read_reader_keeps_its_connection(bool pooled)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var events = new ConcurrentQueue<string>();
        var logger = new CapturingLogger(events.Enqueue);
        var state = new Server
        {
            Execute = async (sql, session, cancellation) =>
            {
                if (sql == "SELECT many")
                {
                    // The statement completes; the end of its implicit transaction then fails (a deferred constraint).
                    await session.SendRawAsync(Backend.Join(Row(1), Row(2), Done("INSERT 0 1"), Error("23505")), cancellation);
                }

                return true;
            },
        };
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await ServeAsync(session, state, cancellation);
                if (session.Received[^1].Type == (byte)'X')
                {
                    events.Enqueue("terminate");
                }
            }
        );
        PostgresSourceOptions options = Options(server.Port);
        options.Pooling = pooled;
        options.Logger = logger;

        await using (var source = new PostgresSource(options))
        {
            DatabaseConnection connection = await source.OpenConnectionAsync(timeout.Token);
            RowReader reader = await connection.CreateCommand("SELECT many").ExecuteReaderAsync(timeout.Token);
            while (await reader.ReadAsync(timeout.Token)) { }

            await connection.DisposeAsync();

            if (pooled)
            {
                await using DatabaseConnection next = await source.OpenConnectionAsync(timeout.Token);
                Assert.Equal(1, await ValueAsync(next, "SELECT 1", timeout.Token));
                Assert.Single(server.Sessions);
            }
        }

        await server.WhenScriptsCompleteAsync().WaitAsync(timeout.Token);
        const string warning =
            "The statements' implicit transaction was rolled back when the reader was disposed with its connection: 23505 (unique_violation).";
        Assert.Equal([warning], logger.Entries.Where(e => e.Level == LogLevel.Warning).Select(e => e.Message));
        if (!pooled)
        {
            List<string> order = [.. events];
            Assert.Contains("terminate", order);
            Assert.True(order.IndexOf(warning) < order.IndexOf("terminate"), string.Join(" | ", order));
        }
    }

    [Fact]
    public async Task A_failed_rollback_on_return_names_its_sqlstate()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var logger = new CapturingLogger();
        var state = new Server
        {
            // The session is inside a transaction block, so the return rolls it back, and the server refuses the ROLLBACK.
            Status = () => 'T',
            Query = sql => sql == "ROLLBACK" ? Backend.Join(Error("57P01"), Ready('I')) : Done("SET"),
        };
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            (session, cancellation) => ServeAsync(session, state, cancellation)
        );
        PostgresSourceOptions options = Options(server.Port);
        options.Logger = logger;

        await using (var source = new PostgresSource(options))
        {
            await using DatabaseConnection connection = await source.OpenConnectionAsync(timeout.Token);
            Assert.Equal(1, await ValueAsync(connection, "SELECT 1", timeout.Token));
        }

        string line = Assert.Single(logger.Lines, l => l.Contains("could not be brought to idle", StringComparison.Ordinal));
        Assert.EndsWith(": 57P01 (admin_shutdown).", line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_readable_idle_socket_is_discarded_at_rent()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var logger = new CapturingLogger();
        var close = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int sessions = 0;
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                if (Interlocked.Increment(ref sessions) > 1)
                {
                    await ServeAsync(session, new Server(), cancellation);
                    return;
                }

                // The first session answers one command, then the server closes it while it sits idle in the pool.
                await ServeAsync(session, new Server { Stop = () => true }, cancellation);
                await close.Task.WaitAsync(cancellation);
                await session.CloseAsync();
                gone.TrySetResult();
            }
        );
        PostgresSourceOptions options = Options(server.Port);
        options.Logger = logger;

        await using var source = new PostgresSource(options);
        await using (DatabaseConnection first = await source.OpenConnectionAsync(timeout.Token))
        {
            Assert.Equal(1, await ValueAsync(first, "SELECT 1", timeout.Token));
        }

        close.SetResult();
        await gone.Task.WaitAsync(timeout.Token);
        // Lets the end of stream reach the client's socket over loopback.
        await Task.Delay(TimeSpan.FromMilliseconds(200), timeout.Token);

        await using (DatabaseConnection second = await source.OpenConnectionAsync(timeout.Token))
        {
            Assert.Equal(1, await ValueAsync(second, "SELECT 1", timeout.Token));
        }

        Assert.Equal(2, server.Sessions.Count);
        Assert.Contains(
            logger.Lines,
            line =>
                line.StartsWith("Evicted a pooled connection", StringComparison.Ordinal)
                && line.EndsWith(": closed by the server.", StringComparison.Ordinal)
        );
    }

    [Theory]
    [InlineData("drained")]
    [InlineData("cancelled")]
    [InlineData("closed")]
    [InlineData("slow")]
    [InlineData("notice")]
    public async Task Idle_rule_order(string outcome)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var cancels = new ConcurrentQueue<int>();
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int[] many = Enumerable.Range(1, 200).ToArray();
        var state = new Server
        {
            Execute = async (sql, session, cancellation) =>
            {
                if (sql != "SELECT many")
                {
                    return true;
                }

                if (outcome is "slow" or "notice")
                {
                    // One row (and a notice the driver buffers with it), then nothing until the cancel: only the drain's
                    // Cancellation Timeout sends it.
                    await session.SendRawAsync(outcome == "notice" ? Backend.Join(Row(1), Notice()) : Row(1), cancellation);
                    await cancelled.Task.WaitAsync(cancellation);
                    await session.SendRawAsync(Error("57014"), cancellation);
                    return true;
                }

                // 200 rows of 15 bytes: under the default MaxDrainBytes, over the 1,024 the cancelled and closed cases set.
                await session.SendRawAsync(Backend.Join([.. many.Select(Row)]), cancellation);
                switch (outcome)
                {
                    case "drained":
                        await session.SendRawAsync(Done("SELECT 200"), cancellation);
                        return true;
                    case "cancelled":
                        await cancelled.Task.WaitAsync(cancellation);
                        await session.SendRawAsync(Error("57014"), cancellation);
                        return true;
                    default:
                        // The cancel is never answered.
                        await release.Task.WaitAsync(cancellation);
                        return false;
                }
            },
        };
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                if (await CancelRequestAsync(session, cancellation) is int processId)
                {
                    cancels.Enqueue(processId);
                    cancelled.TrySetResult();
                    await session.CloseAsync();
                    return;
                }

                await ServeOpenedAsync(session, state, cancellation);
            }
        );
        PostgresSourceOptions options = Options(server.Port);
        // In the drained and cancelled cases it must not expire: the first needs no cancel, and the drain limit sends the
        // second's. In the others it has to, the cancel's connect inside it.
        bool expires = outcome is not ("drained" or "cancelled");
        options.CancellationTimeout = expires ? TimeSpan.FromSeconds(3) : TimeSpan.FromSeconds(20);
        if (outcome is "cancelled" or "closed")
        {
            options.Limits = new DatabaseLimits { MaxDrainBytes = 1024 };
        }

        try
        {
            // Every disposal is bounded, so one that waits with no token fails here instead of hanging the run.
            var source = new PostgresSource(options);
            await using var boundedSource = new BoundedDisposal(source, timeout.Token);
            DatabaseConnection first = await source.OpenConnectionAsync(timeout.Token);
            await using (new BoundedDisposal(first, timeout.Token))
            {
                DatabaseCommand command = first.CreateCommand("SELECT many");
                if (outcome is "slow" or "notice")
                {
                    command.Timeout = TimeSpan.Zero;
                }

                RowReader reader = await command.ExecuteReaderAsync(timeout.Token);
                Assert.True(await reader.ReadAsync(timeout.Token));
                Assert.Equal(1, reader.GetInt32(0));
                var clock = Stopwatch.StartNew();
                await new BoundedDisposal(reader, timeout.Token).DisposeAsync();

                Assert.True(
                    expires || clock.Elapsed < TimeSpan.FromSeconds(10),
                    $"the reader was disposed after {clock.Elapsed}"
                );

                if (outcome != "closed")
                {
                    // Drained, or stopped by the cancel: the same connection runs the next command.
                    Assert.Equal(1, await ValueAsync(first, "SELECT 1", timeout.Token));
                }
            }

            DatabaseConnection second = await source.OpenConnectionAsync(timeout.Token);
            await using (new BoundedDisposal(second, timeout.Token))
            {
                Assert.Equal(1, await ValueAsync(second, "SELECT 1", timeout.Token));
            }

            if (outcome != "drained")
            {
                await cancelled.Task.WaitAsync(timeout.Token);
            }

            Assert.Equal(outcome == "drained" ? 0 : 1, cancels.Count);
            // Only a connection that could not be brought to idle is replaced.
            Assert.Equal(outcome == "closed" ? 2 : 1, server.Sessions.Count - cancels.Count);
        }
        finally
        {
            release.TrySetResult();
        }
    }

    private sealed class BoundedDisposal(IAsyncDisposable inner, CancellationToken cancellation) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => new(inner.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(20), cancellation));
    }

    private static PostgresSourceOptions Options(int port) =>
        new()
        {
            Host = "127.0.0.1",
            Port = port,
            Database = "db",
            Username = "user",
            SslMode = PostgresSslMode.Disable,
            MaximumPoolSize = 1,
        };

    private static async Task<int> ValueAsync(DatabaseConnection connection, string sql, CancellationToken cancellation)
    {
        await using RowReader reader = await connection.CreateCommand(sql).ExecuteReaderAsync(cancellation);
        Assert.True(await reader.ReadAsync(cancellation));
        int value = reader.GetInt32(0);
        Assert.False(await reader.ReadAsync(cancellation));
        return value;
    }

    // Reads a startup; a CancelRequest's process id is returned, any other startup is answered up to ReadyForQuery.
    private static async Task<int?> CancelRequestAsync(ScriptedSession session, CancellationToken cancellation)
    {
        byte[] body = (await session.ReadStartupAsync(cancellation))!.Value.Body;
        if (BinaryPrimitives.ReadInt32BigEndian(body) == CancelCode)
        {
            return BinaryPrimitives.ReadInt32BigEndian(body.AsSpan(4));
        }

        await session.SendAuthenticationOkAsync(cancellation);
        await session.SendAsync((byte)'K', Backend.Join(Backend.Int32(7), Key), cancellation);
        await session.SendReadyForQueryAsync((byte)'I', cancellation);
        return null;
    }

    private static async Task ServeAsync(ScriptedSession session, Server state, CancellationToken cancellation)
    {
        await CancelRequestAsync(session, cancellation);
        await ServeOpenedAsync(session, state, cancellation);
    }

    // Answers each frontend message as a server would, one int4 column per statement; returns after Terminate, at the
    // end of the stream, or when the state says to stop after a ReadyForQuery.
    private static async Task ServeOpenedAsync(ScriptedSession session, Server state, CancellationToken cancellation)
    {
        var statements = new Dictionary<string, string>(StringComparer.Ordinal);
        string sql = "";
        while (await session.ReadMessageAsync(cancellation) is { } message)
        {
            byte[] body = message.Body;
            switch ((char)message.Type)
            {
                case 'Q':
                    await session.SendRawAsync(state.Query(CString(body, 0, out _)), cancellation);
                    break;
                case 'P':
                    string name = CString(body, 0, out int next);
                    sql = CString(body, next, out _);
                    statements[name] = sql;
                    await session.SendRawAsync(Backend.Message('1'), cancellation);
                    break;
                case 'B':
                    CString(body, 0, out int statementAt);
                    sql = statements[CString(body, statementAt, out _)];
                    await session.SendRawAsync(Backend.Message('2'), cancellation);
                    break;
                case 'D':
                    byte[] description = Backend.Message('T', Backend.Int16(1), Backend.Column("a", Int4, 4));
                    await session.SendRawAsync(
                        body[0] == (byte)'S' ? Backend.Join(Backend.Message('t', Backend.Int16(0)), description) : description,
                        cancellation
                    );
                    break;
                case 'E':
                    if (!await state.Execute(sql, session, cancellation))
                    {
                        return;
                    }

                    if (sql != "SELECT many")
                    {
                        await session.SendRawAsync(Backend.Join(Row(1), Done("SELECT 1")), cancellation);
                    }

                    break;
                case 'S':
                    await session.SendRawAsync(Ready(state.Status()), cancellation);
                    if (state.Stop())
                    {
                        return;
                    }

                    break;
                case 'C':
                    await session.SendRawAsync(Backend.Message('3'), cancellation);
                    break;
                case 'X':
                    return;
            }
        }
    }

    private static string CString(byte[] body, int start, out int next)
    {
        int end = Array.IndexOf(body, (byte)0, start);
        next = end + 1;
        return Encoding.UTF8.GetString(body, start, end - start);
    }

    private static List<(byte Type, byte[] Body)> Messages(byte[] written)
    {
        var messages = new List<(byte, byte[])>();
        for (int at = 0; at < written.Length; )
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(written.AsSpan(at + 1));
            messages.Add((written[at], written[(at + 5)..(at + 1 + length)]));
            at += 1 + length;
        }

        return messages;
    }

    private static byte[] Row(int value) => Backend.Message('D', Backend.Int16(1), Backend.Int32(4), Backend.Int32(value));

    private static byte[] Done(string tag) => Backend.Message('C', Backend.CString(tag));

    private static byte[] Ready(char status) => Backend.Message('Z', [(byte)status]);

    private static byte[] Notice() =>
        Backend.Message('N', Backend.Fields(('S', "NOTICE"), ('V', "NOTICE"), ('C', "00000"), ('M', "the scripted notice")));

    private static byte[] Fatal(string code) =>
        Backend.Message('E', Backend.Fields(('S', "FATAL"), ('V', "FATAL"), ('C', code), ('M', "the scripted error")));

    private static byte[] Error(string code) =>
        Backend.Message('E', Backend.Fields(('S', "ERROR"), ('V', "ERROR"), ('C', code), ('M', "the scripted error")));

    // How the emulated server answers: a simple Query's whole answer, and a hook run on each Execute that returns
    // false to stop serving; the rows of any statement but SELECT many are one row holding 1.
    private sealed class Server
    {
        public Func<string, byte[]> Query { get; init; } =
            sql => Backend.Join(Backend.Message('C', Backend.CString(sql.Split(' ')[0])), Ready('I'));

        public Func<string, ScriptedSession, CancellationToken, Task<bool>> Execute { get; init; } =
            (_, _, _) => Task.FromResult(true);

        public Func<bool> Stop { get; init; } = () => false;

        // The transaction status each Sync's ReadyForQuery reports.
        public Func<char> Status { get; init; } = () => 'I';
    }

    // Records every line with its level, and passes each message to also, when given.
    private sealed class CapturingLogger(Action<string>? also = null) : ISimpleLogger
    {
        private readonly ConcurrentQueue<(LogLevel Level, string Message)> _entries = new();

        public string CategoryName => "test";

        public IReadOnlyList<(LogLevel Level, string Message)> Entries => [.. _entries];

        public IReadOnlyList<string> Lines => [.. _entries.Select(e => e.Message)];

        public bool IsEnabled(LogLevel level) => true;

        public void Log(LogLevel level, string message, Exception? exception = null) => Add(level, message);

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) => Add(level, message);

        public void Log(LogEvent logEvent) => Add(logEvent.Level, logEvent.RenderedMessage);

        private void Add(LogLevel level, string message)
        {
            _entries.Enqueue((level, message));
            also?.Invoke(message);
        }
    }
}
