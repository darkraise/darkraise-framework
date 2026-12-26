using System.Buffers.Binary;
using System.Data;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;
using Darkraise.Data.Drivers.SqlServer.Protocol;
using Darkraise.Logging;
using Xunit;
using static Darkraise.Tests.Data.Drivers.SqlServer.TdsWrites;

namespace Darkraise.Tests.Data.Drivers.SqlServer;

public sealed class PoolDriverTests
{
    private const ushort More = 0x0001;
    private const ushort Count = 0x0010;
    private const ushort AttentionAck = 0x0020;
    private const ushort SelectCommand = 0xC1;
    private const byte Open = 0x00;
    private const byte EndOfMessage = 0x01;
    private const long First = 0x0102030405060708;
    private const int DrainLimit = 1024;

    // An int row is 6 bytes: 10 rows stay under the drain limit, 400 pass it.
    private const int FewRows = 10;
    private const int ManyRows = 400;

    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(300);

    [Fact]
    public async Task Reset_bit()
    {
        var writes = new List<ReadOnlyMemory<byte>>();
        await RunPooledAsync(
            async (session, index, cancellation) =>
            {
                Assert.Equal(0, index);
                ScriptedMessage first = await session.ReadMessageAsync(cancellation);
                Assert.Equal(0, first.Status & PacketStatus.ResetConnection);
                await session.SendAsync(SelectOne(), cancellation);

                await AnswerResetAsync(session, SelectOne(), cancellation);

                ScriptedMessage third = await session.ReadMessageAsync(cancellation);
                Assert.NotEqual(0, third.Status & PacketStatus.ResetConnection);
                await session.SendAsync(SelectOne(), cancellation);
            },
            async source =>
            {
                // A rent that ran nothing owes no reset.
                await (await source.OpenConnectionAsync(Token)).DisposeAsync();
                await using (DatabaseConnection connection = await source.OpenConnectionAsync(Token))
                {
                    await AssertOnlyOneAsync(connection);
                }

                await using (DatabaseConnection connection = await source.OpenConnectionAsync(Token))
                {
                    await AssertOnlyOneAsync(connection);
                }

                await using (DatabaseConnection connection = await source.OpenConnectionAsync(Token))
                {
                    DatabaseConnectionException missing = await Assert.ThrowsAsync<DatabaseConnectionException>(() =>
                        connection.CreateCommand("SELECT 1").ExecuteAsync(Token).AsTask()
                    );
                    Assert.True(missing.OutcomeUnknown);
                    Assert.True(connection.IsBroken);
                }
            },
            writes
        );

        // The reset rides on the request itself: one SQL batch per command, and no other message after the login.
        Assert.Equal(
            [
                PacketType.PreLogin,
                PacketType.Login7,
                PacketType.SqlBatch,
                PacketType.SqlBatch,
                PacketType.SqlBatch,
                PacketType.SqlBatch,
            ],
            Messages(writes).Select(m => m.Type)
        );
    }

    // The acknowledgement can be read before the ATTENTION write's own completion runs: the next request on the
    // connection waits for that write, because the stream takes one write at a time.
    [Fact]
    public async Task Next_request_waits_for_the_attention_write()
    {
        var writes = new List<ReadOnlyMemory<byte>>();
        var holding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var batchWhileHeld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        await RunPooledAsync(
            async (session, index, cancellation) =>
            {
                Assert.Equal(0, index);
                await session.ReadMessageAsync(cancellation);
                await SendRowsAsync(session, FewRows, end: false, cancellation);
                await holding.Task.WaitAsync(cancellation);
                await session.SendPacketAsync(EndOfMessage, new TdsTokenBuilder().Done(AttentionAck, 0), cancellation);
                Assert.Equal(PacketType.Attention, (await session.ReadMessageAsync(cancellation)).Type);
                ScriptedMessage next = await session.ReadMessageAsync(cancellation);
                Assert.Equal(PacketType.SqlBatch, next.Type);
                Assert.Equal(0, next.Status & PacketStatus.ResetConnection);
                await session.SendAsync(SelectOne(), cancellation);
            },
            async source =>
            {
                await using DatabaseConnection connection = await source.OpenConnectionAsync(Token);
                RowReader reader = await connection.CreateCommand("SELECT a FROM t").ExecuteReaderAsync(Token);
                using (var cancel = new CancellationTokenSource(Short))
                {
                    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ReadAllAsync(reader, cancel.Token));
                }

                Task next = AssertOnlyOneAsync(connection);
                try
                {
                    Task first = await Task.WhenAny(batchWhileHeld.Task, Task.Delay(TimeSpan.FromMilliseconds(500), Token));
                    Assert.NotSame(batchWhileHeld.Task, first);
                }
                finally
                {
                    release.Set();
                }

                await next;
                Assert.False(connection.IsBroken);
            },
            writes,
            configure: options =>
            {
                Action<ReadOnlyMemory<byte>> record = options.WriteObserver!;
                options.WriteObserver = bytes =>
                {
                    if (bytes.Span[0] == PacketType.Attention)
                    {
                        holding.TrySetResult();
                        release.Wait(TimeSpan.FromSeconds(30));
                    }
                    else if (bytes.Span[0] == PacketType.SqlBatch && holding.Task.IsCompleted && !release.IsSet)
                    {
                        batchWhileHeld.TrySetResult();
                    }

                    record(bytes);
                };
            }
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Command_of_an_earlier_rent_is_refused(bool batch)
    {
        var writes = new List<ReadOnlyMemory<byte>>();
        await RunPooledAsync(
            async (session, index, cancellation) =>
            {
                Assert.Equal(0, index);
                await AnswerUntilClosedAsync(session, cancellation);
            },
            async source =>
            {
                Func<Task>[] stale;
                await using (DatabaseConnection first = await source.OpenConnectionAsync(Token))
                {
                    stale = Executions(first, batch);
                }

                await using DatabaseConnection second = await source.OpenConnectionAsync(Token);
                int sent = writes.Count;
                foreach (Func<Task> execute in stale)
                {
                    await Assert.ThrowsAsync<ObjectDisposedException>(execute);
                }

                Assert.Equal(sent, writes.Count);
                await AssertOnlyOneAsync(second);
            },
            writes
        );
    }

    private static Func<Task>[] Executions(DatabaseConnection connection, bool batch)
    {
        if (batch)
        {
            DatabaseBatch statements = connection.CreateBatch();
            statements.Add("SELECT 1");
            return [() => statements.ExecuteAsync(Token).AsTask(), () => statements.ExecuteReaderAsync(Token).AsTask()];
        }

        DatabaseCommand command = connection.CreateCommand("SELECT 1");
        return [() => command.ExecuteAsync(Token).AsTask(), () => command.ExecuteReaderAsync(Token).AsTask()];
    }

    public static TheoryData<string, bool> IdleCases()
    {
        var data = new TheoryData<string, bool>();
        foreach (string name in new[] { "cancel", "timeout", "unread", "unread-in-transaction", "early-dispose", "raw-begin" })
        {
            data.Add(name, false);
            data.Add(name, true);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(IdleCases))]
    public async Task Idle_rule(string name, bool overLimit)
    {
        int rows = overLimit ? ManyRows : FewRows;
        var writes = new List<ReadOnlyMemory<byte>>();
        await RunPooledAsync(
            async (session, index, cancellation) =>
            {
                Assert.Equal(0, index);
                switch (name)
                {
                    case "cancel":
                    case "timeout":
                        await session.ReadMessageAsync(cancellation);
                        await SendRowsAsync(session, rows, end: false, cancellation);
                        await AnswerAttentionAsync(session, cancellation);
                        break;
                    case "unread":
                        await session.ReadMessageAsync(cancellation);
                        await AnswerUnreadAsync(session, rows, overLimit, cancellation);
                        break;
                    case "unread-in-transaction":
                        await session.ReadMessageAsync(cancellation);
                        await session.SendAsync(BeginAnswer(First), cancellation);
                        await session.ReadMessageAsync(cancellation);
                        await AnswerUnreadAsync(session, rows, overLimit, cancellation);
                        await AnswerRollbackAsync(session, cancellation, restoresLevel: true);
                        break;
                    case "early-dispose":
                        await session.ReadMessageAsync(cancellation);
                        await session.SendAsync(BeginAnswer(First), cancellation);
                        await session.ReadMessageAsync(cancellation);
                        await AnswerUnreadAsync(session, rows, overLimit, cancellation);
                        if (overLimit)
                        {
                            // The drain's attention interrupted the transaction: the caller rolls it back first.
                            await AnswerRollbackAsync(session, cancellation);
                        }

                        await session.ReadMessageAsync(cancellation);
                        await session.SendAsync(SelectOne(), cancellation);
                        if (!overLimit)
                        {
                            await AnswerRollbackAsync(session, cancellation);
                        }

                        break;
                    case "raw-begin":
                        await session.ReadMessageAsync(cancellation);
                        await session.SendAsync(
                            new TdsTokenBuilder().EnvChange(EnvChangeType.BeginTransaction, Bytes(First), []).Done(0, 0),
                            cancellation
                        );
                        await session.ReadMessageAsync(cancellation);
                        await AnswerUnreadAsync(session, rows, overLimit, cancellation);
                        await AnswerRollbackAsync(session, cancellation);
                        break;
                }

                await AnswerResetAsync(session, SelectOne(), cancellation);
            },
            async source =>
            {
                DatabaseConnection connection = await source.OpenConnectionAsync(Token);
                switch (name)
                {
                    case "cancel":
                    {
                        RowReader reader = await connection.CreateCommand("SELECT a FROM t").ExecuteReaderAsync(Token);
                        using var cancel = new CancellationTokenSource(Short);
                        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ReadAllAsync(reader, cancel.Token));
                        break;
                    }
                    case "timeout":
                    {
                        DatabaseCommand command = connection.CreateCommand("SELECT a FROM t");
                        command.Timeout = Short;
                        RowReader reader = await command.ExecuteReaderAsync(Token);
                        await Assert.ThrowsAsync<DatabaseTimeoutException>(() => ReadAllAsync(reader, Token));
                        break;
                    }
                    case "unread":
                        await ReadOneAsync(connection);
                        break;
                    case "unread-in-transaction":
                        // A level the reset would keep: the rollback at the return restores it.
                        await connection.BeginTransactionAsync(IsolationLevel.Serializable, Token);
                        await ReadOneAsync(connection);
                        break;
                    case "early-dispose":
                    {
                        DatabaseTransaction transaction = await connection.BeginTransactionAsync(
                            IsolationLevel.Unspecified,
                            Token
                        );
                        RowReader reader = await ReadOneAsync(connection);
                        await reader.DisposeAsync();
                        Assert.False(connection.IsBroken);
                        if (overLimit)
                        {
                            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                                connection.CreateCommand("SELECT 1").ExecuteAsync(Token).AsTask()
                            );
                            await transaction.RollbackAsync(Token);
                            await AssertOnlyOneAsync(connection);
                        }
                        else
                        {
                            await AssertOnlyOneAsync(connection);
                            await transaction.RollbackAsync(Token);
                        }

                        break;
                    }
                    case "raw-begin":
                        await connection.CreateCommand("BEGIN TRANSACTION").ExecuteAsync(Token);
                        await ReadOneAsync(connection);
                        break;
                }

                // Returned with whatever it holds; the next rent gets the same connection, idle.
                await connection.DisposeAsync();
                await using (DatabaseConnection next = await source.OpenConnectionAsync(Token))
                {
                    await AssertOnlyOneAsync(next);
                }
            },
            writes,
            configure: options =>
            {
                options.Limits = new DatabaseLimits { MaxColumns = 4096, MaxDrainBytes = DrainLimit };
            }
        );

        int attentions = Messages(writes).Count(m => m.Type == PacketType.Attention);
        Assert.Equal(name is "cancel" or "timeout" || overLimit ? 1 : 0, attentions);
    }

    [Fact]
    public async Task Lifetime()
    {
        var clock = new ManualClock();
        var log = new ListLogger();
        int sessions = 0;
        await RunPooledAsync(
            async (session, index, cancellation) =>
            {
                Interlocked.Increment(ref sessions);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(SelectOne(), cancellation);
                await ReadUntilClosedAsync(session, cancellation);
            },
            async source =>
            {
                // Aged at its return: closed there.
                await using (DatabaseConnection connection = await source.OpenConnectionAsync(Token))
                {
                    await AssertOnlyOneAsync(connection);
                    clock.Advance(TimeSpan.FromSeconds(2));
                }

                // Aged while idle: closed at the rent and not handed out.
                await using (DatabaseConnection connection = await source.OpenConnectionAsync(Token))
                {
                    await AssertOnlyOneAsync(connection);
                }

                clock.Advance(TimeSpan.FromSeconds(2));
                await using (DatabaseConnection connection = await source.OpenConnectionAsync(Token))
                {
                    await AssertOnlyOneAsync(connection);
                }
            },
            [],
            configure: options =>
            {
                options.ConnectionLifetime = TimeSpan.FromSeconds(1);
                options.TimeForTest = clock;
                options.Logger = log;
            }
        );

        Assert.Equal(3, sessions);
        Assert.Equal(
            2,
            log.Lines.Count(line =>
                line.Contains("Evicted", StringComparison.Ordinal)
                && line.EndsWith("connection lifetime.", StringComparison.Ordinal)
            )
        );
    }

    [Fact]
    public async Task Readable_while_idle()
    {
        var log = new ListLogger();
        var sent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var returned = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var closedReturned = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await RunPooledAsync(
            async (session, index, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(SelectOne(), cancellation);
                if (index == 0)
                {
                    await returned.Task.WaitAsync(cancellation);
                    await session.SendAsync(new TdsTokenBuilder().Done(0, 0), cancellation);
                    sent.SetResult();
                    await ReadUntilClosedAsync(session, cancellation);
                }
                else if (index == 1)
                {
                    await closedReturned.Task.WaitAsync(cancellation);
                    await session.CloseAsync();
                }
                else
                {
                    await ReadUntilClosedAsync(session, cancellation);
                }
            },
            async source =>
            {
                // An unsolicited token, then the end of the stream: each idle connection is discarded at the rent.
                foreach (TaskCompletionSource signal in new[] { returned, closedReturned })
                {
                    SqlServerConnection inner;
                    await using (DatabaseConnection connection = await source.OpenConnectionAsync(Token))
                    {
                        inner = ((SqlServerLease)connection).Connection;
                        await AssertOnlyOneAsync(connection);
                    }

                    signal.SetResult();
                    using var wait = CancellationTokenSource.CreateLinkedTokenSource(Token);
                    wait.CancelAfter(TimeSpan.FromSeconds(10));
                    while (!inner.Unusable(out _))
                    {
                        await Task.Delay(10, wait.Token);
                    }
                }

                await using (DatabaseConnection connection = await source.OpenConnectionAsync(Token))
                {
                    await AssertOnlyOneAsync(connection);
                }
            },
            [],
            configure: options => options.Logger = log
        );

        await sent.Task;
        string[] evictions = [.. log.Lines.Where(line => line.Contains("Evicted", StringComparison.Ordinal))];
        Assert.Equal(2, evictions.Length);
        Assert.EndsWith("the server sent data while it was idle.", evictions[0], StringComparison.Ordinal);
        Assert.EndsWith("closed by the server.", evictions[1], StringComparison.Ordinal);
    }

    // The rows of one int column; with end the response is complete, without it the message stays open after them.
    private static async Task SendRowsAsync(SqlServerScriptedSession session, int rows, bool end, CancellationToken cancellation)
    {
        var tokens = new TdsTokenBuilder().ColMetadata(new ColumnSpec("a", TdsTokenBuilder.Types.IntN, 4));
        for (int i = 0; i < rows; i++)
        {
            tokens.Row(i);
        }

        if (end)
        {
            await session.SendAsync(tokens.Done(Count, rows, SelectCommand), cancellation);
            return;
        }

        byte[] bytes = tokens.ToArray();
        for (int offset = 0; offset < bytes.Length; offset += 4000)
        {
            await session.SendPacketAsync(
                Open,
                new TdsTokenBuilder().Raw(bytes[offset..Math.Min(bytes.Length, offset + 4000)]),
                cancellation
            );
        }
    }

    // A result the caller leaves unread: under the drain limit it is sent whole and drained; over it the message stays
    // open and the drain's attention ends it.
    private static async Task AnswerUnreadAsync(
        SqlServerScriptedSession session,
        int rows,
        bool overLimit,
        CancellationToken cancellation
    )
    {
        await SendRowsAsync(session, rows, end: !overLimit, cancellation);
        if (overLimit)
        {
            await AnswerAttentionAsync(session, cancellation);
        }
    }

    private static async Task AnswerAttentionAsync(SqlServerScriptedSession session, CancellationToken cancellation)
    {
        Assert.Equal(PacketType.Attention, (await session.ReadMessageAsync(cancellation)).Type);
        await session.SendPacketAsync(EndOfMessage, new TdsTokenBuilder().Done(AttentionAck, 0), cancellation);
    }

    private static async Task AnswerRollbackAsync(
        SqlServerScriptedSession session,
        CancellationToken cancellation,
        bool restoresLevel = false
    )
    {
        ScriptedMessage rollback = await session.ReadMessageAsync(cancellation);
        Assert.Equal(0, rollback.Status & PacketStatus.ResetConnection);
        string text = BatchText(rollback.Payload.Span);
        Assert.Contains("ROLLBACK TRANSACTION", text, StringComparison.Ordinal);
        Assert.Equal(restoresLevel, text.Contains("ISOLATION LEVEL READ COMMITTED", StringComparison.Ordinal));
        await session.SendAsync(
            new TdsTokenBuilder().Done(More, 0).EnvChange(EnvChangeType.RollbackTransaction, [], Bytes(First)).Done(0, 0),
            cancellation
        );
    }

    // The next rent's first request: it carries the reset bit, and its answer opens with the acknowledgement.
    private static async Task AnswerResetAsync(
        SqlServerScriptedSession session,
        TdsTokenBuilder answer,
        CancellationToken cancellation
    )
    {
        ScriptedMessage request = await session.ReadMessageAsync(cancellation);
        Assert.Equal(PacketType.SqlBatch, request.Type);
        Assert.NotEqual(0, request.Status & PacketStatus.ResetConnection);
        await session.SendAsync(
            new TdsTokenBuilder().EnvChange(EnvChangeType.ResetAck, [], []).Raw(answer.ToArray()),
            cancellation
        );
    }

    private static async Task ReadAllAsync(RowReader reader, CancellationToken cancellationToken)
    {
        while (await reader.ReadAsync(cancellationToken)) { }
    }

    private static async Task<RowReader> ReadOneAsync(DatabaseConnection connection)
    {
        RowReader reader = await connection.CreateCommand("SELECT a FROM t").ExecuteReaderAsync(Token);
        Assert.True(await reader.ReadAsync(Token));
        Assert.Equal(0, reader.GetInt32(0));
        return reader;
    }

    // The command sees only its own result: one row holding 1, then nothing.
    private static async Task AssertOnlyOneAsync(DatabaseConnection connection)
    {
        RowReader reader = await connection.CreateCommand("SELECT 1").ExecuteReaderAsync(Token);
        await using (reader)
        {
            Assert.True(await reader.ReadAsync(Token));
            Assert.Equal(1, reader.GetInt32(0));
            Assert.False(await reader.ReadAsync(Token));
            Assert.False(await reader.NextResultAsync(Token));
        }
    }

    // Answers every request with SelectOne, after the reset's acknowledgement where the request asked for the reset.
    private static async Task AnswerUntilClosedAsync(SqlServerScriptedSession session, CancellationToken cancellation)
    {
        try
        {
            while (true)
            {
                ScriptedMessage request = await session.ReadMessageAsync(cancellation);
                var answer = new TdsTokenBuilder();
                if ((request.Status & PacketStatus.ResetConnection) != 0)
                {
                    answer.EnvChange(EnvChangeType.ResetAck, [], []);
                }

                await session.SendAsync(answer.Raw(SelectOne().ToArray()), cancellation);
            }
        }
        catch (Exception e) when (e is not OperationCanceledException || !cancellation.IsCancellationRequested)
        {
            // The client closed the connection.
        }
    }

    private static async Task ReadUntilClosedAsync(SqlServerScriptedSession session, CancellationToken cancellation)
    {
        try
        {
            while (true)
            {
                await session.ReadMessageAsync(cancellation);
            }
        }
        catch (Exception e) when (e is not OperationCanceledException || !cancellation.IsCancellationRequested)
        {
            // The client closed the connection.
        }
    }

    private static TdsTokenBuilder SelectOne() =>
        new TdsTokenBuilder()
            .ColMetadata(new ColumnSpec("a", TdsTokenBuilder.Types.IntN, 4))
            .Row(1)
            .Done(Count, 1, SelectCommand);

    private static TdsTokenBuilder BeginAnswer(long descriptor) =>
        new TdsTokenBuilder().EnvChange(EnvChangeType.BeginTransaction, Bytes(descriptor), []).Done(More, 0).Done(0, 0);

    private static byte[] Bytes(long descriptor)
    {
        byte[] bytes = new byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(bytes, descriptor);
        return bytes;
    }

    private static string BatchText(ReadOnlySpan<byte> payload) => Encoding.Unicode.GetString(payload[22..]);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // A pooled source of at most one connection on a scripted server; the script runs once per connection the pool
    // opens, with the connection's index.
    private static async Task RunPooledAsync(
        Func<SqlServerScriptedSession, int, CancellationToken, Task> afterLogin,
        Func<SqlServerSource, Task> client,
        List<ReadOnlyMemory<byte>> writes,
        Action<SqlServerSourceOptions>? configure = null
    )
    {
        int sessions = -1;
        await using SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                int index = Interlocked.Increment(ref sessions);
                await session.AcceptLoginAsync(cancellationToken: cancellation);
                await afterLogin(session, index, cancellation);
            }
        );
        SqlServerSourceOptions options = new()
        {
            DataSource = $"127.0.0.1,{server.Port}",
            UserId = "user",
            Password = "password",
            InitialCatalog = "darkraise",
            RootCertificate = SqlServerScriptedServer.RootPath,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            MaxPoolSize = 1,
            // The scripted server shares a loaded test process: the default 2 s bound on the attention's
            // acknowledgement closed the connection on a busy runner. A case that needs an unanswered attention to
            // close the connection sets its own bound in configure.
            CancellationTimeout = TimeSpan.FromSeconds(30),
            WriteObserver = bytes =>
            {
                lock (writes)
                {
                    writes.Add(bytes.ToArray());
                }
            },
        };
        configure?.Invoke(options);
        await using (var source = new SqlServerSource(options))
        {
            await client(source);
        }

        await server.WhenScriptsCompleteAsync();
    }

    private sealed class ListLogger : ISimpleLogger
    {
        private readonly List<string> _lines = [];

        public string[] Lines
        {
            get
            {
                lock (_lines)
                {
                    return [.. _lines];
                }
            }
        }

        public string CategoryName => "test";

        public bool IsEnabled(LogLevel level) => true;

        public void Log(LogLevel level, string message, Exception? exception = null)
        {
            lock (_lines)
            {
                _lines.Add(message);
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
