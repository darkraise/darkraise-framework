using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Pooling;
using Darkraise.Data.Drivers.Postgres;
using Darkraise.Data.Drivers.Postgres.Protocol;
using Darkraise.Data.Testing;
using Darkraise.Logging;
using Darkraise.Tests.Data.Drivers.Pooling;
using Darkraise.Tests.Data.Drivers.Postgres;

namespace Darkraise.Tests.Data.Drivers;

// Acceptance tests of the PostgreSQL driver sweep spec (docs/dforge/specs/2026-12-01-data-postgres-sweep-design.md),
// written from its Acceptance section. A test is named a<n>_...; the statements that need the end-of-epic pool run (A30)
// or are tagged demo (A16, A29, A31, A37, A38) have no test here. The tests that need a server read the servers file named
// by DARKRAISE_DATA_SERVERS (tools/data/servers.py up) and skip without one; the others script a server on the loopback
// interface or feed the connection a fixed byte stream.
public sealed class DataPostgresSweepAcceptance
{
    private const int Int4 = 23;
    private const int TextOid = 25;
    private const int CancelCode = 80877102;
    private static readonly byte[] Key = [9, 8, 7, 6];
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    // ------------------------------------------------------------------ A1

    [Fact]
    public async Task a1_a_failed_pipelined_begin_is_sent_after_the_closes_and_answered_by_the_servers_error()
    {
        // SELECT a runs twice and is prepared; the transaction's first SELECT b is b's second run, so it is prepared too and
        // evicts a (Max Auto Prepare 1): a's Close must lead the pipeline.
        var stream = new ScriptedStream(
            Backend.Join(
                Selected('I'),
                Preparing('I'),
                Selected('I'),
                Backend.Message('3'),
                Error("25001"),
                Ready('I'),
                Backend.Message('3'),
                Error("25001"),
                Ready('I')
            )
        );
        var writes = new List<byte[]>();
        PostgresSourceOptions options = StreamOptions(writes);
        options.MaxAutoPrepare = 1;
        await using PostgresConnection connection = PostgresConnection.ForStream(stream, options);
        Assert.Equal(7, await ValueAsync(connection, "SELECT a"));
        Assert.Equal(7, await ValueAsync(connection, "SELECT a"));
        Assert.Equal(7, await ValueAsync(connection, "SELECT b"));
        writes.Clear();

        DatabaseTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead);
        DatabaseServerException failure = await Assert.ThrowsAsync<DatabaseServerException>(() =>
            ValueAsync(connection, "SELECT b")
        );

        Assert.Equal("25001", failure.SqlState);
        byte[] write = Assert.Single(writes);
        List<(char Type, byte[] Body)> sent = Messages(write);
        // Close a, then BEGIN as Parse/Bind/Execute, then SELECT b as Parse/Describe/Bind/Execute, and one Sync last.
        Assert.Equal("CPBEPDBES", string.Concat(sent.Select(m => m.Type)));
        Assert.Equal("BEGIN ISOLATION LEVEL REPEATABLE READ", ParseText(sent[1].Body));
        Assert.Equal("SELECT b", ParseText(sent[4].Body));
        Assert.Single(sent, m => m.Type == 'S');
        Assert.False(connection.IsBroken);
        await transaction.RollbackAsync();

        // In a batch the BEGIN's error belongs to no statement.
        var batchStream = new ScriptedStream(Backend.Join(Error("25001"), Ready('I')));
        var batchWrites = new List<byte[]>();
        await using PostgresConnection batchConnection = PostgresConnection.ForStream(batchStream, StreamOptions(batchWrites));
        DatabaseTransaction batched = await batchConnection.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        DatabaseBatch batch = batchConnection.CreateBatch();
        batch.Add("SELECT a");
        batch.Add("SELECT b");
        DatabaseServerException batchFailure = await Assert.ThrowsAsync<DatabaseServerException>(() =>
            batch.ExecuteAsync().AsTask()
        );
        Assert.Equal("25001", batchFailure.SqlState);
        Assert.Null(batchFailure.StatementIndex);
        Assert.Single(batchWrites);
        Assert.Equal("BEGIN ISOLATION LEVEL READ COMMITTED", ParseText(Messages(batchWrites[0])[0].Body));
        await batched.RollbackAsync();
    }

    // ------------------------------------------------------------------ A2

    [Fact]
    public async Task a2_a_transactions_insert_is_invisible_to_another_connection_until_commit_and_absent_after_rollback()
    {
        foreach (DatabaseServer server in Servers())
        {
            await using var source = new PostgresSource(ServerOptions(server));
            string table = "qa_sweep_a2_" + Guid.NewGuid().ToString("N");
            await using (DatabaseConnection setup = await source.OpenConnectionAsync())
            {
                await ExecAsync(setup, $"CREATE TABLE {table} (v int)");
            }

            try
            {
                foreach (
                    IsolationLevel level in new[]
                    {
                        IsolationLevel.Unspecified,
                        IsolationLevel.ReadUncommitted,
                        IsolationLevel.ReadCommitted,
                        IsolationLevel.RepeatableRead,
                        IsolationLevel.Serializable,
                    }
                )
                {
                    await using DatabaseConnection writer = await source.OpenConnectionAsync();
                    await using DatabaseConnection observer = await source.OpenConnectionAsync();

                    DatabaseTransaction rolledBack = await writer.BeginTransactionAsync(level);
                    await ExecAsync(writer, $"INSERT INTO {table} VALUES (1)");
                    Assert.Equal(0L, await CountAsync(observer, $"SELECT count(*) FROM {table}"));
                    Assert.Equal(1L, await CountAsync(writer, $"SELECT count(*) FROM {table}"));
                    await rolledBack.RollbackAsync();
                    Assert.Equal(0L, await CountAsync(observer, $"SELECT count(*) FROM {table}"));
                    Assert.Equal(0L, await CountAsync(writer, $"SELECT count(*) FROM {table}"));

                    DatabaseTransaction committed = await writer.BeginTransactionAsync(level);
                    await ExecAsync(writer, $"INSERT INTO {table} VALUES (2)");
                    Assert.Equal(0L, await CountAsync(observer, $"SELECT count(*) FROM {table}"));
                    await committed.CommitAsync();
                    Assert.Equal(1L, await CountAsync(observer, $"SELECT count(*) FROM {table}"));
                    await ExecAsync(writer, $"DELETE FROM {table}");
                }
            }
            finally
            {
                await using DatabaseConnection cleanup = await source.OpenConnectionAsync();
                await ExecAsync(cleanup, $"DROP TABLE IF EXISTS {table}");
            }
        }
    }

    // ------------------------------------------------------------------ A3

    [Theory]
    [InlineData("timeout")]
    [InlineData("token")]
    public async Task a3_a_cancel_answering_the_pipelined_begin_surfaces_and_the_connection_stays_usable(string how)
    {
        using var guard = new CancellationTokenSource(Bound);
        var cancelSeen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pipelineRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, ct) =>
            {
                if (!await HandshakeAsync(session, () => cancelSeen.TrySetResult(), ct))
                {
                    return;
                }

                await ServeAsync(
                    session,
                    ct,
                    async (unit, index) =>
                    {
                        if (index == 0)
                        {
                            pipelineRead.TrySetResult();
                            await cancelSeen.Task.WaitAsync(ct);
                            await session.SendRawAsync(
                                Backend.Join(Error("57014", "canceling statement due to user request"), Ready('I')),
                                ct
                            );
                        }
                        else
                        {
                            await session.SendRawAsync(Selected('I', 42), ct);
                        }
                    }
                );
            }
        );
        PostgresSourceOptions options = TcpOptions(server.Port);
        options.CommandTimeout = how == "timeout" ? TimeSpan.FromMilliseconds(400) : TimeSpan.Zero;
        await using var source = new PostgresSource(options);
        await using DatabaseConnection connection = await source.OpenConnectionAsync(guard.Token);
        DatabaseTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, guard.Token);

        using var token = new CancellationTokenSource();
        Task<int> first = ValueAsync(connection, "SELECT 1", how == "token" ? token.Token : CancellationToken.None);
        if (how == "token")
        {
            await pipelineRead.Task.WaitAsync(guard.Token);
            await token.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        }
        else
        {
            await Assert.ThrowsAsync<DatabaseTimeoutException>(() => first);
        }

        Assert.False(((PostgresConnection)connection).IsBroken);
        ScriptedSession main = server.Sessions.First(s => s.Received.Any(m => m.Type == (byte)'S'));
        int receivedSoFar = main.Received.Count;
        InvalidOperationException refused = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ValueAsync(connection, "SELECT 2", guard.Token)
        );
        Assert.Contains("RollbackAsync", refused.Message, StringComparison.Ordinal);
        await transaction.RollbackAsync(guard.Token);
        Assert.Equal(receivedSoFar, main.Received.Count);

        Assert.Equal(42, await ValueAsync(connection, "SELECT 3", guard.Token));
        Assert.False(((PostgresConnection)connection).IsBroken);
        Assert.Equal(1, server.Sessions.Count(s => s.Received.Any(m => m.Type == (byte)'S')));
    }

    // ------------------------------------------------------------------ A4

    [Fact]
    public async Task a4_a_stale_timer_callback_does_not_cancel_a_wait_that_has_no_timeout()
    {
        using var guard = new CancellationTokenSource(Bound);
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, ct) =>
            {
                if (await HandshakeAsync(session, null, ct))
                {
                    await ServeAsync(session, ct, (_, _) => Task.CompletedTask);
                }
            }
        );
        var cancelSent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        PostgresSourceOptions options = TcpOptions(server.Port);
        options.BeforeCancelSend = _ =>
        {
            cancelSent.TrySetResult();
            return Task.CompletedTask;
        };
        await using var source = new PostgresSource(options);
        await using DatabaseConnection connection = await source.OpenConnectionAsync(guard.Token);
        CommandCancellation cancellation = ((PostgresConnection)connection).Cancellation;

        cancellation.Begin(TimeSpan.FromMilliseconds(10));
        cancellation.Arm(CancellationToken.None);
        cancellation.Disarm();
        await Task.Delay(50, guard.Token);
        cancellation.Begin(Timeout.InfiniteTimeSpan);
        cancellation.Arm(CancellationToken.None);
        cancellation.OnTimer();
        cancellation.Disarm();

        Task winner = await Task.WhenAny(cancelSent.Task, Task.Delay(500, guard.Token));
        Assert.NotSame(cancelSent.Task, winner);
        Assert.Single(server.Sessions);
    }

    // ------------------------------------------------------------------ A5

    [Fact]
    public async Task a5_a_cancelled_token_stops_read_async_even_when_the_next_row_is_buffered()
    {
        using var guard = new CancellationTokenSource(Bound);
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, ct) =>
            {
                if (!await HandshakeAsync(session, null, ct))
                {
                    return;
                }

                await ServeAsync(
                    session,
                    ct,
                    (_, index) => session.SendRawAsync(index == 0 ? Selected('I', 1, 2, 3) : Selected('I', 9), ct)
                );
            }
        );
        await using var source = new PostgresSource(TcpOptions(server.Port));
        await using DatabaseConnection connection = await source.OpenConnectionAsync(guard.Token);

        RowReader reader = await connection.CreateCommand("SELECT a").ExecuteReaderAsync(guard.Token);
        Assert.True(await reader.ReadAsync(guard.Token));
        Assert.Equal(1, reader.GetInt32(0));
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        await Task.Delay(100, guard.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.ReadAsync(cancelled.Token).AsTask());
        await reader.DisposeAsync();

        Assert.Equal(9, await ValueAsync(connection, "SELECT a", guard.Token));
        Assert.False(((PostgresConnection)connection).IsBroken);
        Assert.Single(server.Sessions);
    }

    // ------------------------------------------------------------------ A6

    [Fact]
    public async Task a6_a_pooled_connection_disposed_with_a_fully_read_undisposed_reader_logs_and_keeps_its_session()
    {
        using var guard = new CancellationTokenSource(Bound);
        var logger = new SweepLogger();
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, ct) =>
            {
                if (await HandshakeAsync(session, null, ct))
                {
                    await ServeAsync(
                        session,
                        ct,
                        (unit, index) => AnswerAsync(session, unit, index == 0 ? StatementsEndError() : Selected('I', 5), ct)
                    );
                }
            }
        );
        PostgresSourceOptions options = TcpOptions(server.Port);
        options.Pooling = true;
        options.Logger = logger;
        await using var source = new PostgresSource(options);

        DatabaseConnection first = await source.OpenConnectionAsync(guard.Token);
        RowReader reader = await first.CreateCommand("SELECT a").ExecuteReaderAsync(guard.Token);
        Assert.True(await reader.ReadAsync(guard.Token));
        Assert.False(await reader.ReadAsync(guard.Token));
        await first.DisposeAsync();

        string warning = Assert.Single(
            logger.Lines,
            l => l.StartsWith("Warning:", StringComparison.Ordinal) && l.Contains("23505", StringComparison.Ordinal)
        );
        Assert.Contains("rolled back", warning, StringComparison.Ordinal);
        AssertNoForbidden(logger.Lines);

        await using DatabaseConnection second = await source.OpenConnectionAsync(guard.Token);
        Assert.Equal(5, await ValueAsync(second, "SELECT a", guard.Token));
        Assert.Single(server.Sessions);
    }

    [Fact]
    public async Task a6_an_unpooled_connection_in_the_same_state_logs_the_same_warning_before_it_closes()
    {
        using var guard = new CancellationTokenSource(Bound);
        var logger = new SweepLogger();
        var loggedWhenClosed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, ct) =>
            {
                if (!await HandshakeAsync(session, null, ct))
                {
                    return;
                }

                await ServeAsync(session, ct, (unit, _) => AnswerAsync(session, unit, StatementsEndError(), ct));
                loggedWhenClosed.TrySetResult(logger.Text);
            }
        );
        PostgresSourceOptions options = TcpOptions(server.Port);
        options.Logger = logger;
        await using var source = new PostgresSource(options);

        DatabaseConnection connection = await source.OpenConnectionAsync(guard.Token);
        RowReader reader = await connection.CreateCommand("SELECT a").ExecuteReaderAsync(guard.Token);
        Assert.True(await reader.ReadAsync(guard.Token));
        Assert.False(await reader.ReadAsync(guard.Token));
        await connection.DisposeAsync();

        string atClose = await loggedWhenClosed.Task.WaitAsync(guard.Token);
        Assert.Contains("23505", atClose, StringComparison.Ordinal);
        Assert.Contains("rolled back", atClose, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ A7

    [Fact]
    public async Task a7_next_result_throws_the_statements_end_error_and_the_readers_dispose_then_throws_nothing()
    {
        var stream = new ScriptedStream(StatementsEndError());
        await using PostgresConnection connection = PostgresConnection.ForStream(stream, StreamOptions([]));
        RowReader reader = await connection.CreateCommand("SELECT a").ExecuteReaderAsync();

        Assert.True(await reader.ReadAsync());
        Assert.False(await reader.ReadAsync());
        DatabaseServerException failure = await Assert.ThrowsAsync<DatabaseServerException>(() =>
            reader.NextResultAsync().AsTask()
        );
        Assert.Equal("23505", failure.SqlState);

        await reader.DisposeAsync();
    }

    // ------------------------------------------------------------------ A8

    [Fact]
    public async Task a8_a_pipeline_larger_than_both_socket_buffers_with_a_huge_first_answer_completes_without_a_command_timeout()
    {
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        const int statements = 3;
        const int rowBytes = 8 * 1024;
        const int rows = 256;
        byte[] value = new byte[rowBytes];
        Array.Fill(value, (byte)'z');
        byte[] row = Backend.Message('D', Backend.Int16(1), Backend.Int32(rowBytes), value);
        byte[] large = Backend.Join(
            Backend.Message('1'),
            Backend.Message('2'),
            Backend.Message('T', Backend.Int16(1), Backend.Column("v", TextOid, -1)),
            Backend.Join([.. Enumerable.Repeat(row, rows)]),
            Backend.Message('C', Backend.CString("SELECT 256"))
        );
        Assert.True((long)rowBytes * rows >= 2 * 1024 * 1024);
        byte[] empty = Backend.Join(
            Backend.Message('1'),
            Backend.Message('2'),
            Backend.Message('T', Backend.Int16(1), Backend.Column("v", TextOid, -1)),
            Backend.Message('C', Backend.CString("SELECT 0"))
        );
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, ct) =>
            {
                if (!await HandshakeAsync(session, null, ct))
                {
                    return;
                }

                await ReadThroughAsync(session, 'E', ct);
                await session.SendRawAsync(large, ct);
                for (int i = 1; i < statements; i++)
                {
                    await ReadThroughAsync(session, 'E', ct);
                    await session.SendRawAsync(empty, ct);
                }

                await ReadThroughAsync(session, 'S', ct);
                await session.SendReadyForQueryAsync((byte)'I', ct);
                await session.ReadMessageAsync(ct);
            },
            new ScriptedServerOptions { ReceiveBufferSize = 4096, SendBufferSize = 4096 }
        );
        int lastWrite = 0;
        PostgresSourceOptions options = TcpOptions(server.Port);
        options.SocketBufferSize = 4096;
        options.CommandTimeout = TimeSpan.Zero;
        options.WriteObserver = bytes => lastWrite = bytes.Length;
        await using var source = new PostgresSource(options);
        await using DatabaseConnection connection = await source.OpenConnectionAsync(guard.Token);
        DatabaseBatch batch = connection.CreateBatch();
        string parameter = new('p', 17 * 1024);
        for (int i = 0; i < statements; i++)
        {
            batch.Add("SELECT $1::text AS v").Add(parameter);
        }

        int read = 0;
        async Task ReadAllAsync()
        {
            await using RowReader reader = await batch.ExecuteReaderAsync(guard.Token);
            do
            {
                while (await reader.ReadAsync(guard.Token))
                {
                    read++;
                }
            } while (await reader.NextResultAsync(guard.Token));
        }

        Task run = ReadAllAsync();
        if (await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(10), guard.Token)) != run)
        {
            foreach (ScriptedSession session in server.Sessions)
            {
                await session.AbortAsync();
            }

            Assert.Fail("The batch and its rows did not complete within 10 s.");
        }

        await run;
        Assert.Equal(rows, read);
        Assert.InRange(lastWrite, 48 * 1024, 64 * 1024);
    }

    // ------------------------------------------------------------------ A9

    [Fact]
    public async Task a9_disposing_a_fully_read_reader_allocates_nothing()
    {
        Assert.SkipWhen(
            IsDebugBuild,
            "Allocation is measured in Release: run tools/test.sh --project core -c Release a9_disposing"
        );
        byte[] answer = Backend.Join(
            Backend.Message('1'),
            Backend.Message('2'),
            Backend.Message('T', Backend.Int16(1), Backend.Column("a", Int4, 4)),
            Backend.Message('D', Backend.Int16(1), Backend.Int32(4), Backend.Int32(1)),
            Backend.Message('C', Backend.CString("SELECT 1")),
            Ready('I')
        );
        var stream = new ScriptedStream(Backend.Join(answer, answer));
        await using PostgresConnection connection = PostgresConnection.ForStream(stream, StreamOptions([]));
        await using (RowReader warm = await connection.CreateCommand("SELECT a FROM t").ExecuteReaderAsync())
        {
            while (await warm.ReadAsync()) { }
        }

        RowReader reader = await connection.CreateCommand("SELECT a FROM t").ExecuteReaderAsync();
        while (await reader.ReadAsync()) { }

        long before = GC.GetAllocatedBytesForCurrentThread();
        await reader.DisposeAsync();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0L, allocated);
    }

    // ------------------------------------------------------------------ A10

    [Theory]
    [InlineData("before AuthenticationOk")]
    [InlineData("after AuthenticationOk")]
    public async Task a10_a_message_above_64_kib_before_the_first_ready_for_query_is_refused(string when)
    {
        using var guard = new CancellationTokenSource(Bound);
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, ct) =>
            {
                if (await session.ReadStartupAsync(ct) is null)
                {
                    return;
                }

                if (when == "after AuthenticationOk")
                {
                    await session.SendAuthenticationOkAsync(ct);
                }

                await session.SendRawAsync(ParameterStatus("big", new string('a', 70_000)), ct);
                await session.ReadMessageAsync(ct);
            }
        );
        await using var source = new PostgresSource(TcpOptions(server.Port));

        DatabaseProtocolException failure = await Assert.ThrowsAnyAsync<DatabaseProtocolException>(async () =>
        {
            await using DatabaseConnection connection = await source.OpenConnectionAsync(guard.Token);
        });

        Assert.Contains("startup", failure.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("MaxMessageBytes", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task a10_a_message_above_64_kib_is_read_after_the_first_ready_for_query()
    {
        using var guard = new CancellationTokenSource(Bound);
        byte[] big = Encoding.ASCII.GetBytes(new string('b', 70_000));
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, ct) =>
            {
                if (await HandshakeAsync(session, null, ct))
                {
                    await ServeAsync(
                        session,
                        ct,
                        (_, _) =>
                            session.SendRawAsync(
                                Backend.Join(
                                    Backend.Message('1'),
                                    Backend.Message('2'),
                                    Backend.Message('T', Backend.Int16(1), Backend.Column("t", TextOid, -1)),
                                    Backend.Message('D', Backend.Int16(1), Backend.Int32(big.Length), big),
                                    Backend.Message('C', Backend.CString("SELECT 1")),
                                    Ready('I')
                                ),
                                ct
                            )
                    );
                }
            }
        );
        await using var source = new PostgresSource(TcpOptions(server.Port));
        await using DatabaseConnection connection = await source.OpenConnectionAsync(guard.Token);

        await using RowReader reader = await connection.CreateCommand("SELECT t").ExecuteReaderAsync(guard.Token);
        Assert.True(await reader.ReadAsync(guard.Token));
        Assert.Equal(70_000, reader.GetString(0).Length);
    }

    // ------------------------------------------------------------------ A11

    [Fact]
    public async Task a11_parameter_status_names_and_values_past_256_kib_in_total_fail_the_connection()
    {
        using var guard = new CancellationTokenSource(Bound);

        // Four values of 60,000 characters are 240,000 bytes of values: under 256 KiB, accepted.
        await using (ScriptedServer under = await ParameterServerAsync(4))
        {
            await using var source = new PostgresSource(TcpOptions(under.Port));
            await using DatabaseConnection connection = await source.OpenConnectionAsync(guard.Token);
            Assert.False(((PostgresConnection)connection).IsBroken);
        }

        // Five are 300,000: past 256 KiB.
        await using ScriptedServer over = await ParameterServerAsync(5);
        await using var refused = new PostgresSource(TcpOptions(over.Port));
        await Assert.ThrowsAnyAsync<DatabaseProtocolException>(async () =>
        {
            await using DatabaseConnection connection = await refused.OpenConnectionAsync(guard.Token);
        });
    }

    private static async Task<ScriptedServer> ParameterServerAsync(int count) =>
        await ScriptedServer.StartAsync(
            async (session, ct) =>
            {
                if (await session.ReadStartupAsync(ct) is null)
                {
                    return;
                }

                await session.SendAuthenticationOkAsync(ct);
                await session.SendAsync((byte)'K', Backend.Join(Backend.Int32(7), Key), ct);
                for (int i = 0; i < count; i++)
                {
                    await session.SendRawAsync(ParameterStatus("qa_param_" + i, new string('v', 60_000)), ct);
                }

                await session.SendReadyForQueryAsync((byte)'I', ct);
                await session.ReadMessageAsync(ct);
            }
        );

    // ------------------------------------------------------------------ A12

    [Fact]
    public async Task a12_a_refused_sqlstate_during_startup_is_a_protocol_exception_with_the_value_escaped_and_capped()
    {
        using var guard = new CancellationTokenSource(Bound);
        foreach (
            (string code, string expected, string absent) in new[]
            {
                ("ab\ncd", "ab\\ncd", "ab\ncd"),
                ("ABCDEFGHIJKLMNOPQRSTUVWXYZ", "ABCDEFGHIJKLMNOP", "ABCDEFGHIJKLMNOPQ"),
                ("x\u2028y", "x\\u2028y", "\u2028"),
                ("2305", "2305", "23050"),
            }
        )
        {
            await using ScriptedServer server = await ScriptedServer.StartAsync(
                async (session, ct) =>
                {
                    if (await session.ReadStartupAsync(ct) is not null)
                    {
                        await session.SendRawAsync(Error(code, "boom", severity: "FATAL"), ct);
                        await session.ReadMessageAsync(ct);
                    }
                }
            );
            await using var source = new PostgresSource(TcpOptions(server.Port));

            DatabaseProtocolException failure = await Assert.ThrowsAnyAsync<DatabaseProtocolException>(async () =>
            {
                await using DatabaseConnection connection = await source.OpenConnectionAsync(guard.Token);
            });

            Assert.Contains(expected, failure.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(absent, failure.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task a12_a_refused_sqlstate_during_a_command_breaks_the_connection_so_a_pooled_rent_gets_a_new_session()
    {
        using var guard = new CancellationTokenSource(Bound);
        int served = 0;
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, ct) =>
            {
                if (await HandshakeAsync(session, null, ct))
                {
                    await ServeAsync(
                        session,
                        ct,
                        (unit, _) =>
                            AnswerAsync(
                                session,
                                unit,
                                Interlocked.Increment(ref served) == 1
                                    ? Backend.Join(Error("a-b!?", "boom"), Ready('I'))
                                    : Selected('I', 5),
                                ct
                            )
                    );
                }
            }
        );
        PostgresSourceOptions options = TcpOptions(server.Port);
        options.Pooling = true;
        await using var source = new PostgresSource(options);

        await using (DatabaseConnection first = await source.OpenConnectionAsync(guard.Token))
        {
            DatabaseProtocolException failure = await Assert.ThrowsAnyAsync<DatabaseProtocolException>(() =>
                ValueAsync(first, "SELECT a", guard.Token)
            );
            Assert.Contains("a-b!?", failure.Message, StringComparison.Ordinal);
        }

        await using DatabaseConnection second = await source.OpenConnectionAsync(guard.Token);
        Assert.Equal(5, await ValueAsync(second, "SELECT a", guard.Token));
        Assert.Equal(2, server.Sessions.Count);
    }

    [Fact]
    public async Task a12_an_unrecognised_severity_with_s_error_is_an_ordinary_server_error()
    {
        var stream = new ScriptedStream(
            Backend.Join(
                Backend.Message('E', Backend.Fields(('S', "ERROR"), ('V', "BOGUS"), ('C', "22012"), ('M', "division by zero"))),
                Ready('I'),
                Selected('I', 7)
            )
        );
        await using PostgresConnection connection = PostgresConnection.ForStream(stream, StreamOptions([]));

        DatabaseServerException failure = await Assert.ThrowsAsync<DatabaseServerException>(() =>
            ValueAsync(connection, "SELECT 1/0")
        );

        Assert.Equal("22012", failure.SqlState);
        Assert.False(connection.IsBroken);
        Assert.Equal(7, await ValueAsync(connection, "SELECT 7"));
    }

    // ------------------------------------------------------------------ A13

    [Fact]
    public async Task a13_server_text_reaches_no_exception_message_with_a_line_break_or_bidirectional_control()
    {
        const string nasty = "x\r\ny\u2028z\u2029\u202Ea\u2066b";
        byte[] error = Backend.Message(
            'E',
            Backend.Fields(
                ('S', "ERR" + nasty),
                ('V', "ERROR"),
                ('C', "23505"),
                ('M', "msg " + nasty),
                ('D', "detail " + nasty),
                ('s', "schema" + nasty),
                ('t', "table" + nasty),
                ('c', "column" + nasty),
                ('n', "constraint" + nasty)
            )
        );
        PostgresSourceOptions options = StreamOptions([]);
        options.IncludeErrorDetail = true;
        var stream = new ScriptedStream(Backend.Join(error, Ready('I')));
        await using PostgresConnection connection = PostgresConnection.ForStream(stream, options);

        DatabaseServerException failure = await Assert.ThrowsAsync<DatabaseServerException>(() =>
            ValueAsync(connection, "SELECT 1")
        );

        AssertNoForbidden(failure.Message);
        Assert.Contains("23505", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task a13_server_text_reaches_neither_the_connect_failure_message_nor_the_refused_sqlstate_message_unescaped()
    {
        using var guard = new CancellationTokenSource(Bound);
        const string nasty = "x\r\ny\u2028z\u202Ea";
        await using ScriptedServer failing = await ScriptedServer.StartAsync(
            async (session, ct) =>
            {
                if (await session.ReadStartupAsync(ct) is not null)
                {
                    await session.SendRawAsync(Error("28P01", "bad " + nasty, severity: "FATAL " + nasty), ct);
                    await session.ReadMessageAsync(ct);
                }
            }
        );
        PostgresSourceOptions options = TcpOptions(failing.Port);
        options.IncludeErrorDetail = true;
        await using var source = new PostgresSource(options);
        Exception connect = await Assert.ThrowsAnyAsync<DatabaseException>(async () =>
        {
            await using DatabaseConnection connection = await source.OpenConnectionAsync(guard.Token);
        });
        for (Exception? e = connect; e is not null; e = e.InnerException)
        {
            AssertNoForbidden(e.Message);
        }

        await using ScriptedServer refusing = await ScriptedServer.StartAsync(
            async (session, ct) =>
            {
                if (await session.ReadStartupAsync(ct) is not null)
                {
                    await session.SendRawAsync(Error("a" + nasty, "boom"), ct);
                    await session.ReadMessageAsync(ct);
                }
            }
        );
        await using var refusedSource = new PostgresSource(TcpOptions(refusing.Port));
        DatabaseProtocolException refused = await Assert.ThrowsAnyAsync<DatabaseProtocolException>(async () =>
        {
            await using DatabaseConnection connection = await refusedSource.OpenConnectionAsync(guard.Token);
        });
        AssertNoForbidden(refused.Message);
    }

    [Fact]
    public async Task a13_the_notice_line_the_executing_line_and_the_getter_failure_carry_no_line_break_or_bidirectional_control()
    {
        const string nasty = "x\r\ny\u2028z\u2029\u202Ea\u2066b";
        var logger = new SweepLogger();
        byte[] notice = Backend.Message(
            'N',
            Backend.Fields(('S', "WARN" + nasty), ('V', "WARN" + nasty), ('C', "01000"), ('M', "hi " + nasty))
        );
        byte[] nullInt = Backend.Join(
            Backend.Message('1'),
            Backend.Message('2'),
            Backend.Message('T', Backend.Int16(1), Backend.Column("col" + nasty, Int4, 4)),
            Backend.Message('D', Backend.Int16(1), Backend.Int32(-1)),
            Backend.Message('C', Backend.CString("SELECT 1")),
            Ready('I')
        );
        PostgresSourceOptions options = StreamOptions([]);
        options.Logger = logger;
        options.LogParameters = true;
        var stream = new ScriptedStream(Backend.Join(notice, nullInt));
        await using PostgresConnection connection = PostgresConnection.ForStream(stream, options);

        DatabaseCommand command = connection.CreateCommand("SELECT $1 -- " + nasty);
        command.Parameters.Add("value " + nasty + " 'quoted'");
        await using RowReader reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Exception getter = Assert.ThrowsAny<Exception>(() => reader.GetInt32(0));

        AssertNoForbidden(getter.Message);
        Assert.Contains(logger.Lines, l => l.Contains("notice", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(logger.Lines, l => l.Contains("Executing", StringComparison.Ordinal));
        AssertNoForbidden(logger.Lines);
    }

    [Fact]
    public async Task a13_a_10000_character_text_value_logs_at_most_256_characters_plus_the_omitted_count_with_quotes_doubled()
    {
        var logger = new SweepLogger();
        PostgresSourceOptions options = StreamOptions([]);
        options.Logger = logger;
        options.LogParameters = true;
        var stream = new ScriptedStream(Selected('I'));
        await using PostgresConnection connection = PostgresConnection.ForStream(stream, options);
        string value = "'" + new string('x', 9_999);

        DatabaseCommand command = connection.CreateCommand("SELECT $1");
        command.Parameters.Add(value);
        await using RowReader reader = await command.ExecuteReaderAsync();

        string line = Assert.Single(logger.Lines, l => l.Contains("Executing", StringComparison.Ordinal));
        Assert.Contains("''", line, StringComparison.Ordinal);
        string logged = line[(line.IndexOf("Parameters:", StringComparison.Ordinal) + "Parameters:".Length)..];
        Assert.InRange(logged.Count(c => c == 'x'), 250, 256);
        Match omitted = Regex.Match(line, @"…\(\+(\d+) chars\)");
        Assert.True(omitted.Success, line);
        Assert.InRange(int.Parse(omitted.Groups[1].Value, CultureInfo.InvariantCulture), 9_744, 9_746);
        Assert.True(line.Length < 1_000, $"the line is {line.Length} characters");
    }

    // ------------------------------------------------------------------ A14

    [Fact]
    public async Task a14_a_malformed_notice_response_breaks_the_connection_with_no_logger_attached()
    {
        byte[] malformed = Backend.Message('N', Encoding.ASCII.GetBytes("SNO TERMINATOR"));
        var stream = new ScriptedStream(Backend.Join(Backend.Message('1'), Backend.Message('2'), malformed, Selected('I')));
        PostgresSourceOptions options = StreamOptions([]);
        Assert.Null(options.Logger);
        await using PostgresConnection connection = PostgresConnection.ForStream(stream, options);

        await Assert.ThrowsAnyAsync<DatabaseProtocolException>(async () =>
        {
            await using RowReader reader = await connection.CreateCommand("SELECT 1").ExecuteReaderAsync();
            while (await reader.ReadAsync()) { }
        });

        Assert.True(connection.IsBroken);
    }

    // ------------------------------------------------------------------ A15

    [Theory]
    [InlineData("25P04", "transaction_timeout")]
    [InlineData("2203G", "sql_json_item_cannot_be_cast_to_target_type")]
    [InlineData("428C9", "generated_always")]
    [InlineData("55P04", "unsafe_new_enum_value_usage")]
    public async Task a15_new_sqlstates_render_with_their_condition_names(string code, string name)
    {
        var stream = new ScriptedStream(Backend.Join(Error(code, "failed"), Ready('I')));
        await using PostgresConnection connection = PostgresConnection.ForStream(stream, StreamOptions([]));

        DatabaseServerException failure = await Assert.ThrowsAsync<DatabaseServerException>(() =>
            ValueAsync(connection, "SELECT 1")
        );

        Assert.Equal(code, failure.SqlState);
        Assert.Contains($"{code} ({name})", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task a15_an_unknown_code_in_a_known_class_renders_the_classs_name()
    {
        var stream = new ScriptedStream(Backend.Join(Error("22ZZZ", "failed"), Ready('I')));
        await using PostgresConnection connection = PostgresConnection.ForStream(stream, StreamOptions([]));

        DatabaseServerException failure = await Assert.ThrowsAsync<DatabaseServerException>(() =>
            ValueAsync(connection, "SELECT 1")
        );

        Assert.Matches(new Regex(@"22ZZZ \(data[ _]exception class\)"), failure.Message);
        Assert.DoesNotContain("unknown condition", failure.Message, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ A17, A18

    [Fact]
    public async Task a17_a_non_ascii_scram_password_on_a_runtime_that_cannot_normalise_logs_one_warning_without_its_characters()
    {
        using var guard = new CancellationTokenSource(Bound);
        const string password = "\uFB01üß";
        var logger = new SweepLogger();
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, ct) =>
            {
                if (await session.ReadStartupAsync(ct) is null)
                {
                    return;
                }

                await session.SendAuthenticationAsync(10, Encoding.ASCII.GetBytes("SCRAM-SHA-256\0\0"), ct);
                await session.ReadMessageAsync(ct);
                await session.CloseAsync();
            }
        );
        PostgresSourceOptions options = TcpOptions(server.Port);
        options.Password = password;
        options.Logger = logger;
        options.ScramNormaliserForTests = static _ => throw new PlatformNotSupportedException();
        await using var source = new PostgresSource(options);

        await Assert.ThrowsAnyAsync<DatabaseException>(async () =>
        {
            await using DatabaseConnection connection = await source.OpenConnectionAsync(guard.Token);
        });

        List<string> warnings =
        [
            .. logger.Lines.Where(l =>
                l.StartsWith("Warning:", StringComparison.Ordinal) && l.Contains("normalis", StringComparison.OrdinalIgnoreCase)
            ),
        ];
        string warning = Assert.Single(warnings);
        foreach (char c in password)
        {
            Assert.DoesNotContain(c.ToString(), logger.Text, StringComparison.Ordinal);
        }

        Assert.DoesNotContain(password, warning, StringComparison.Ordinal);
    }

    [Fact]
    public async Task a18_the_nfkc_assertion_is_its_own_test_skipped_not_passed_when_the_runtime_cannot_normalise()
    {
        string assembly = Path.Combine(AppContext.BaseDirectory, "Darkraise.Tests.dll");
        Assert.True(File.Exists(assembly), assembly);
        const string authentication = "Darkraise.Tests.Data.Drivers.Postgres.AuthenticationTests";

        (int exit, string output) normalising = await RunTestsAsync(assembly, authentication, invariant: false);
        (int exit, string output) invariant = await RunTestsAsync(assembly, authentication, invariant: true);

        Assert.Equal(0, normalising.exit);
        Assert.Equal(0, invariant.exit);
        int skippedNormalising = Count(normalising.output, "skipped");
        int skippedInvariant = Count(invariant.output, "skipped");
        Assert.Equal(0, skippedNormalising);
        Assert.Equal(1, skippedInvariant);
        Assert.Equal(Count(normalising.output, "total"), Count(invariant.output, "total"));
        Assert.Equal(Count(normalising.output, "succeeded") - 1, Count(invariant.output, "succeeded"));
        Assert.Equal(0, Count(invariant.output, "failed"));
    }

    // ------------------------------------------------------------------ A19, A20, A21, A22

    [Fact]
    public void a19_to_string_quotes_a_value_starting_with_equals_and_rounds_sub_second_timeouts_up()
    {
        foreach (string value in new[] { "=secret", "=", "==x" })
        {
            var options = new PostgresSourceOptions
            {
                Host = "h",
                Username = "u",
                Database = value,
                ApplicationName = value,
            };
            PostgresSourceOptions parsed = PostgresSourceOptions.Parse(options.ToString());
            Assert.Equal(value, parsed.Database);
            Assert.Equal(value, parsed.ApplicationName);
        }

        var timeouts = new PostgresSourceOptions
        {
            Host = "h",
            Username = "u",
            CommandTimeout = TimeSpan.FromMilliseconds(500),
            Timeout = TimeSpan.FromMilliseconds(500),
            CancellationTimeout = TimeSpan.FromMilliseconds(1),
        };
        string text = timeouts.ToString();
        Assert.Matches(new Regex(@"(^|;)\s*Command Timeout=1(;|$)"), text);
        Assert.Matches(new Regex(@"(^|;)\s*Timeout=1(;|$)"), text);
        Assert.Matches(new Regex(@"(^|;)\s*Cancellation Timeout=1(;|$)"), text);
        Assert.DoesNotMatch(new Regex(@"Timeout=0(;|$)"), text);
        PostgresSourceOptions again = PostgresSourceOptions.Parse(text);
        Assert.Equal(TimeSpan.FromSeconds(1), again.CommandTimeout);
    }

    [Fact]
    public void a20_idle_lifetime_beyond_the_timer_range_is_accepted_and_a_pruning_interval_beyond_it_is_refused()
    {
        PostgresSourceOptions options = PostgresSourceOptions.Parse("Host=h;Username=u;Connection Idle Lifetime=5000000");
        Assert.Equal(TimeSpan.FromSeconds(5_000_000), options.ConnectionIdleLifetime);

        Assert.ThrowsAny<ArgumentException>(() =>
            PostgresSourceOptions.Parse("Host=h;Username=u;Connection Pruning Interval=5000000")
        );
    }

    [Fact]
    public void a21_database_limits_refuse_zero_and_negative_values_naming_the_property()
    {
        (string Name, Func<int, DatabaseLimits> Create)[] setters =
        [
            ("MaxFieldBytes", v => new DatabaseLimits { MaxFieldBytes = v }),
            ("MaxRowBytes", v => new DatabaseLimits { MaxRowBytes = v }),
            ("MaxMessageBytes", v => new DatabaseLimits { MaxMessageBytes = v }),
            ("MaxArrayLength", v => new DatabaseLimits { MaxArrayLength = v }),
            ("MaxDrainBytes", v => new DatabaseLimits { MaxDrainBytes = v }),
            ("MaxColumns", v => new DatabaseLimits { MaxColumns = v }),
            ("MaxScramIterations", v => new DatabaseLimits { MaxScramIterations = v }),
        ];
        Assert.Equal(7, setters.Length);
        foreach ((string name, Func<int, DatabaseLimits> create) in setters)
        {
            foreach (int bad in new[] { 0, -1 })
            {
                ArgumentOutOfRangeException failure = Assert.Throws<ArgumentOutOfRangeException>(() => create(bad));
                Assert.True(
                    failure.ParamName == name || failure.Message.Contains(name, StringComparison.Ordinal),
                    $"{name} = {bad}: {failure.Message}"
                );
            }

            Assert.NotNull(create(1));
            Assert.NotNull(create(int.MaxValue));
        }
    }

    [Fact]
    public void a22_a_cleared_writer_has_no_open_bind_and_a_refused_sql_text_has_no_inner_exception()
    {
        using var writer = new MessageWriter();
        writer.BeginBind("", "", [], 1);
        Assert.ThrowsAny<ArgumentException>(() => writer.WriteBindValue(int.MaxValue));
        writer.Clear();

        Assert.Equal(0, writer.Written.Length);
        Assert.Throws<InvalidOperationException>(() => writer.WriteBindNull());
        Assert.Throws<InvalidOperationException>(() => writer.EndBind([]));

        ArgumentException refused = Assert.ThrowsAny<ArgumentException>(() => writer.WriteParse("", "SELECT '\uD800'", []));
        Assert.Null(refused.InnerException);
        ArgumentException refusedQuery = Assert.ThrowsAny<ArgumentException>(() => writer.WriteQuery("SELECT '\uD800'"));
        Assert.Null(refusedQuery.InnerException);
    }

    [Fact]
    public async Task a22_a_command_whose_sql_is_refused_throws_with_no_inner_exception()
    {
        var stream = new ScriptedStream([]);
        await using PostgresConnection connection = PostgresConnection.ForStream(stream, StreamOptions([]));

        Exception refused = await Assert.ThrowsAnyAsync<Exception>(() =>
            connection.CreateCommand("SELECT '\uD800'").ExecuteReaderAsync().AsTask()
        );

        Assert.Null(refused.InnerException);
    }

    // ------------------------------------------------------------------ A24

    [Fact]
    public async Task a24_the_scripted_servers_dispose_rethrows_a_scripts_own_failure()
    {
        var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, ct) =>
            {
                await session.ReadStartupAsync(ct);
                failed.TrySetResult();
                throw new InvalidOperationException("the script failed on its own");
            }
        );
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", server.Port);
        await client.GetStream().WriteAsync(StartupBytes());
        await failed.Task.WaitAsync(Bound);
        await Task.Delay(100);

        InvalidOperationException thrown = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            server.DisposeAsync().AsTask()
        );

        Assert.Equal("the script failed on its own", thrown.Message);
    }

    [Fact]
    public async Task a24_the_scripted_servers_dispose_swallows_shutdown_exceptions()
    {
        foreach (
            Func<Exception> shutdown in new Func<Exception>[]
            {
                () => new OperationCanceledException(),
                () => new ObjectDisposedException("stream"),
                () => new IOException("closed"),
                () => new SocketException((int)SocketError.ConnectionReset),
            }
        )
        {
            var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            ScriptedServer server = await ScriptedServer.StartAsync(
                async (session, ct) =>
                {
                    await session.ReadStartupAsync(ct);
                    reached.TrySetResult();
                    throw shutdown();
                }
            );
            using var client = new TcpClient();
            await client.ConnectAsync("127.0.0.1", server.Port);
            await client.GetStream().WriteAsync(StartupBytes());
            await reached.Task.WaitAsync(Bound);
            await Task.Delay(50);

            await server.DisposeAsync();
        }

        // A script still waiting for the client when the server stops ends with a shutdown exception.
        ScriptedServer waiting = await ScriptedServer.StartAsync(async (session, ct) => await session.ReadMessageAsync(ct));
        using var idle = new TcpClient();
        await idle.ConnectAsync("127.0.0.1", waiting.Port);
        await Task.Delay(100);
        await waiting.DisposeAsync();
    }

    // ------------------------------------------------------------------ A25, A28

    [Fact]
    public async Task a25_a_filter_naming_no_behaviour_test_gives_one_failing_row_in_both_hosts()
    {
        string directory = Directory.CreateTempSubdirectory("qa-sweep-a25-").FullName;
        try
        {
            string servers = Path.Combine(directory, "servers.json");
            await File.WriteAllTextAsync(
                servers,
                """[{"id": "postgres-18", "provider": "postgres", "version": "18", "host": "127.0.0.1", "port": 1, "user": "u", "password": "p", "database": "d"}]"""
            );
            Dictionary<string, string?> announced = new()
            {
                ["DARKRAISE_DATA_SERVERS"] = servers,
                ["DARKRAISE_DATA_TESTS"] = "no_such_behaviour_test",
                ["DARKRAISE_DATA_REQUIRE"] = null,
            };
            Dictionary<string, string?> unannounced = new()
            {
                ["DARKRAISE_DATA_SERVERS"] = null,
                ["DARKRAISE_DATA_TESTS"] = "no_such_behaviour_test",
                ["DARKRAISE_DATA_REQUIRE"] = null,
            };
            string xunit = Path.Combine(AppContext.BaseDirectory, "Darkraise.Tests.dll");
            string native = Path.Combine(AppContext.BaseDirectory, "darkraise-data-tests.dll");
            string[] xunitArguments = [xunit, "--filter-class", "Darkraise.Tests.Data.Behaviour.BehaviourSuiteTests"];

            (int exit, string output) = await RunAsync(xunitArguments, announced);
            Assert.NotEqual(0, exit);
            Assert.Equal(1, Count(output, "failed"));
            Assert.Contains("matches no behaviour test", output, StringComparison.Ordinal);

            (exit, output) = await RunAsync([native], announced);
            Assert.Equal(1, exit);
            Assert.Contains("FAIL Behaviour_suite", output, StringComparison.Ordinal);
            Assert.Contains("matches no behaviour test", output, StringComparison.Ordinal);
            Assert.Contains("result: 1 passed, 1 failed, 0 skipped", output, StringComparison.Ordinal);

            (exit, output) = await RunAsync(xunitArguments, unannounced);
            Assert.Equal(0, exit);
            Assert.Equal(0, Count(output, "failed"));
            Assert.Equal(2, Count(output, "skipped"));
            Assert.Contains("no database server announced", output, StringComparison.Ordinal);

            (exit, output) = await RunAsync([native], unannounced);
            Assert.Equal(0, exit);
            Assert.Contains("skip Behaviour_suite no database server announced", output, StringComparison.Ordinal);
            Assert.Contains("result: 0 passed, 0 failed, 2 skipped", output, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task a28_the_bench_started_from_its_build_output_reports_aot_false()
    {
        string bench = Path.Combine(AppContext.BaseDirectory, "darkraise-bench.dll");
        Assert.True(File.Exists(bench), bench);
        string directory = Directory.CreateTempSubdirectory("qa-sweep-a28-").FullName;
        try
        {
            string png = Path.Combine(directory, "one.png");
            await File.WriteAllBytesAsync(
                png,
                Convert.FromBase64String(
                    "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="
                )
            );

            (int exit, string output) = await RunAsync(
                [bench, "run", "png.decode", "--warmup", "0", "--passes", "1", "--options", "{}", png],
                new Dictionary<string, string?>()
            );

            Assert.Equal(0, exit);
            string json = output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Last(l => l.TrimStart().StartsWith('{'));
            using System.Text.Json.JsonDocument document = System.Text.Json.JsonDocument.Parse(json);
            Assert.Equal(System.Text.Json.JsonValueKind.False, document.RootElement.GetProperty("aot").ValueKind);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    // ------------------------------------------------------------------ A32

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task a32_a_transactions_first_command_through_the_write_pump_completes_and_the_ready_count_matches_the_server(
        bool reset
    )
    {
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        int readyByServer = 0;
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, ct) =>
            {
                if (!await HandshakeAsync(session, null, ct))
                {
                    return;
                }

                int commands = 0;
                await ServeAsync(
                    session,
                    ct,
                    async (unit, _) =>
                    {
                        bool query = unit[^1].Type == (byte)'Q';
                        commands++;
                        if (reset && commands == 1 && !query)
                        {
                            await session.SendRawAsync(Selected('I', 1), ct);
                            return;
                        }

                        if (query)
                        {
                            Interlocked.Increment(ref readyByServer);
                            await session.SendRawAsync(
                                Backend.Join(Backend.Message('C', Backend.CString("RESET")), Ready('I')),
                                ct
                            );
                        }
                        else
                        {
                            Interlocked.Increment(ref readyByServer);
                            await session.SendRawAsync(
                                Backend.Join(
                                    Backend.Message('1'),
                                    Backend.Message('2'),
                                    Backend.Message('C', Backend.CString("BEGIN")),
                                    Backend.Message('1'),
                                    Backend.Message('2'),
                                    Backend.Message('T', Backend.Int16(1), Backend.Column("v", TextOid, -1)),
                                    Backend.Message('C', Backend.CString("SELECT 0")),
                                    Ready('T')
                                ),
                                ct
                            );
                        }
                    }
                );
            },
            new ScriptedServerOptions { ReceiveBufferSize = 4096, SendBufferSize = 4096 }
        );
        PostgresSourceOptions options = TcpOptions(server.Port);
        options.SocketBufferSize = 4096;
        options.CommandTimeout = TimeSpan.Zero;
        await using var source = new PostgresSource(options);
        await using DatabaseConnection raw = await source.OpenConnectionAsync(guard.Token);
        var connection = (PostgresConnection)raw;

        if (reset)
        {
            Assert.Equal(1, await ValueAsync(connection, "SELECT 1", guard.Token));
            Assert.True(await connection.ReturnToIdleAsync());
        }

        DatabaseTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, guard.Token);
        DatabaseCommand command = connection.CreateCommand("SELECT $1::text");
        command.Parameters.Add(new string('q', 20 * 1024));
        int before = Volatile.Read(ref readyByServer);
        Task run = Task.Run(
            async () =>
            {
                await using RowReader reader = await command.ExecuteReaderAsync(guard.Token);
                while (await reader.ReadAsync(guard.Token)) { }
            },
            guard.Token
        );
        if (await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(15), guard.Token)) != run)
        {
            foreach (ScriptedSession session in server.Sessions)
            {
                await session.AbortAsync();
            }

            Assert.Fail("The transaction's first command did not complete within 15 s.");
        }

        await run;
        Assert.Equal(reset ? 2 : 1, Volatile.Read(ref readyByServer) - before);
        Assert.Equal(Volatile.Read(ref readyByServer) - before, connection.LastExpectedReadyForTests);
        await transaction.RollbackAsync(guard.Token);
    }

    // ------------------------------------------------------------------ A33

    [Fact]
    public async Task a33_a_rollback_that_fails_during_the_return_to_the_pool_logs_its_sqlstate_and_condition()
    {
        using var guard = new CancellationTokenSource(Bound);
        var logger = new SweepLogger();
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, ct) =>
            {
                if (!await HandshakeAsync(session, null, ct))
                {
                    return;
                }

                await ServeAsync(
                    session,
                    ct,
                    async (unit, index) =>
                    {
                        if (unit[^1].Type == (byte)'Q')
                        {
                            await session.SendRawAsync(Backend.Join(Error("40P01", "deadlock detected"), Ready('I')), ct);
                        }
                        else
                        {
                            await session.SendRawAsync(
                                Backend.Join(
                                    Backend.Message('1'),
                                    Backend.Message('2'),
                                    Backend.Message('C', Backend.CString("BEGIN")),
                                    Backend.Message('1'),
                                    Backend.Message('2'),
                                    Backend.Message('T', Backend.Int16(1), Backend.Column("a", Int4, 4)),
                                    Backend.Message('D', Backend.Int16(1), Backend.Int32(4), Backend.Int32(1)),
                                    Backend.Message('C', Backend.CString("SELECT 1")),
                                    Ready('T')
                                ),
                                ct
                            );
                        }
                    }
                );
            }
        );
        PostgresSourceOptions options = TcpOptions(server.Port);
        options.Pooling = true;
        options.Logger = logger;
        await using var source = new PostgresSource(options);

        DatabaseConnection connection = await source.OpenConnectionAsync(guard.Token);
        await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, guard.Token);
        Assert.Equal(1, await ValueAsync(connection, "SELECT 1", guard.Token));
        await connection.DisposeAsync();

        string line = Assert.Single(
            logger.Lines,
            l => l.StartsWith("Warning:", StringComparison.Ordinal) && l.Contains("40P01", StringComparison.Ordinal)
        );
        Assert.Contains("40P01 (deadlock_detected)", line, StringComparison.Ordinal);
        AssertNoForbidden(logger.Lines);
    }

    // ------------------------------------------------------------------ A34

    [Fact]
    public async Task a34_pool_dispose_waits_for_an_eviction_that_started_before_it()
    {
        var driver = new FakeDriver { CloseGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        var pool = new ConnectionPool<FakeConnection>(new ConnectionPoolOptions("host:5432/db", MaximumSize: 2), driver);
        FakeConnection connection = await pool.RentAsync(CancellationToken.None);
        connection.Broken = true;
        pool.Return(connection);

        Task dispose = pool.DisposeAsync().AsTask();
        await Task.Delay(300);
        Assert.False(dispose.IsCompleted);

        driver.CloseGate!.SetResult();
        await dispose.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(0, driver.Open);
    }

    [Fact]
    public async Task a34_pool_dispose_waits_for_a_reset_and_the_close_that_follows_it()
    {
        var driver = new FakeDriver
        {
            ResetGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
            CloseGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
            ResetSucceeds = false,
        };
        var pool = new ConnectionPool<FakeConnection>(new ConnectionPoolOptions("host:5432/db", MaximumSize: 2), driver);
        FakeConnection connection = await pool.RentAsync(CancellationToken.None);
        connection.Idle = false;
        pool.Return(connection);

        Task dispose = pool.DisposeAsync().AsTask();
        await Task.Delay(300);
        Assert.False(dispose.IsCompleted);

        driver.ResetGate!.SetResult();
        await Task.Delay(300);
        Assert.False(dispose.IsCompleted);

        driver.CloseGate!.SetResult();
        await dispose.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(0, driver.Open);
    }

    // ------------------------------------------------------------------ A35

    [Fact]
    public async Task a35_a_server_refused_pipelined_begin_gives_the_servers_error_and_the_first_commands_insert_never_commits()
    {
        foreach (DatabaseServer server in Servers())
        {
            PostgresSourceOptions options = ServerOptions(server);
            options.Pooling = false;
            await using var source = new PostgresSource(options);
            string table = "qa_sweep_a35_" + Guid.NewGuid().ToString("N");
            await using DatabaseConnection observer = await source.OpenConnectionAsync();
            await ExecAsync(observer, $"CREATE TABLE {table} (v int)");
            try
            {
                await using var writer = (PostgresConnection)await source.OpenConnectionAsync();
                writer.BeginTextForTests = "BEGIN ISOLATION LEVELL NONSENSE";
                DatabaseTransaction transaction = await writer.BeginTransactionAsync(IsolationLevel.ReadCommitted);

                DatabaseServerException failure = await Assert.ThrowsAsync<DatabaseServerException>(() =>
                    ExecAsync(writer, $"INSERT INTO {table} VALUES (1)")
                );

                Assert.Equal("42601", failure.SqlState);
                Assert.Equal(0L, await CountAsync(observer, $"SELECT count(*) FROM {table}"));
                await transaction.RollbackAsync();
                Assert.Equal(0L, await CountAsync(observer, $"SELECT count(*) FROM {table}"));
                Assert.Equal(0L, await CountAsync(writer, $"SELECT count(*) FROM {table}"));
            }
            finally
            {
                await ExecAsync(observer, $"DROP TABLE IF EXISTS {table}");
            }
        }
    }

    // ------------------------------------------------------------------ A36

    [Fact]
    public async Task a36_after_a_failed_begin_a_command_is_refused_until_rollback_and_writes_nothing()
    {
        var stream = new ScriptedStream(Backend.Join(Error("25001"), Ready('I'), Selected('I', 3)));
        var writes = new List<byte[]>();
        await using PostgresConnection connection = PostgresConnection.ForStream(stream, StreamOptions(writes));
        DatabaseTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        await Assert.ThrowsAsync<DatabaseServerException>(() => ValueAsync(connection, "SELECT 1"));
        Assert.Single(writes);

        InvalidOperationException refused = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ValueAsync(connection, "SELECT 2")
        );
        Assert.Contains("RollbackAsync", refused.Message, StringComparison.Ordinal);
        DatabaseBatch batch = connection.CreateBatch();
        batch.Add("SELECT 3");
        await Assert.ThrowsAsync<InvalidOperationException>(() => batch.ExecuteAsync().AsTask());
        Assert.Single(writes);

        await transaction.RollbackAsync();
        Assert.Single(writes);
        Assert.Equal(3, await ValueAsync(connection, "SELECT 4"));
        Assert.Equal(2, writes.Count);
    }

    [Fact]
    public async Task a36_after_a_statement_that_ended_the_transaction_a_command_is_refused_until_rollback_and_writes_nothing()
    {
        var stream = new ScriptedStream(Backend.Join(Begun(), Selected('I', 1), Selected('I', 3)));
        var writes = new List<byte[]>();
        await using PostgresConnection connection = PostgresConnection.ForStream(stream, StreamOptions(writes));
        DatabaseTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        Assert.Equal(1, await ValueAsync(connection, "SELECT 1"));
        Assert.Single(writes);

        InvalidOperationException refused = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ValueAsync(connection, "SELECT 2")
        );
        Assert.Contains("RollbackAsync", refused.Message, StringComparison.Ordinal);
        Assert.Single(writes);

        await transaction.RollbackAsync();
        Assert.Single(writes);
        Assert.Equal(3, await ValueAsync(connection, "SELECT 4"));
    }

    // ------------------------------------------------------------------ helpers

    private static bool IsDebugBuild =>
        typeof(DatabaseSource).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true;

    private static List<DatabaseServer> Servers()
    {
        List<DatabaseServer> servers =
        [
            .. DatabaseServers.FromEnvironment().Servers.Where(server => server.Provider == "postgres"),
        ];
        Assert.SkipUnless(servers.Count > 0, "no PostgreSQL server announced in DARKRAISE_DATA_SERVERS");
        return servers;
    }

    private static PostgresSourceOptions ServerOptions(DatabaseServer server) =>
        new()
        {
            Host = server.Host,
            Port = server.Port,
            Database = server.Database,
            Username = server.User,
            Password = server.Password,
            SslMode = PostgresSslMode.VerifyFull,
            RootCertificate = server.Ca,
            ApplicationName = "qa-sweep-" + Guid.NewGuid().ToString("N"),
        };

    private static PostgresSourceOptions TcpOptions(int port) =>
        new()
        {
            Host = "127.0.0.1",
            Port = port,
            Username = "user",
            SslMode = PostgresSslMode.Disable,
            MaxAutoPrepare = 0,
            Pooling = false,
            // It bounds the cancel's connect too, which the default 2 s can miss on a loaded host.
            CancellationTimeout = TimeSpan.FromSeconds(30),
        };

    private static PostgresSourceOptions StreamOptions(List<byte[]> writes) =>
        new()
        {
            Host = "127.0.0.1",
            Username = "user",
            SslMode = PostgresSslMode.Disable,
            MaxAutoPrepare = 0,
            WriteObserver = bytes => writes.Add(bytes.ToArray()),
        };

    private static async Task ExecAsync(DatabaseConnection connection, string sql) =>
        await connection.CreateCommand(sql).ExecuteAsync();

    private static async Task<long> CountAsync(DatabaseConnection connection, string sql)
    {
        await using RowReader reader = await connection.CreateCommand(sql).ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return reader.GetInt64(0);
    }

    private static async Task<int> ValueAsync(
        DatabaseConnection connection,
        string sql,
        CancellationToken cancellationToken = default
    )
    {
        await using RowReader reader = await connection.CreateCommand(sql).ExecuteReaderAsync(cancellationToken);
        Assert.True(await reader.ReadAsync(cancellationToken));
        return reader.GetInt32(0);
    }

    // Answers a startup with AuthenticationOk, BackendKeyData and ReadyForQuery; false for a CancelRequest (which it reports)
    // or a client that left.
    private static async Task<bool> HandshakeAsync(ScriptedSession session, Action? onCancel, CancellationToken cancellation)
    {
        ReceivedMessage? startup = await session.ReadStartupAsync(cancellation);
        if (startup is null)
        {
            return false;
        }

        if (BinaryPrimitives.ReadInt32BigEndian(startup.Value.Body) == CancelCode)
        {
            onCancel?.Invoke();
            await session.CloseAsync();
            return false;
        }

        await session.SendAuthenticationOkAsync(cancellation);
        await session.SendAsync((byte)'K', Backend.Join(Backend.Int32(7), Key), cancellation);
        await session.SendReadyForQueryAsync((byte)'I', cancellation);
        return true;
    }

    // Reads one pipeline (up to its Sync) or one simple Query at a time and hands it to respond until the client leaves.
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1068:CancellationToken parameters must come last")]
    private static async Task ServeAsync(
        ScriptedSession session,
        CancellationToken cancellation,
        Func<List<ReceivedMessage>, int, Task> respond
    )
    {
        int index = 0;
        while (true)
        {
            var unit = new List<ReceivedMessage>();
            ReceivedMessage? message;
            do
            {
                message = await session.ReadMessageAsync(cancellation);
                if (message is null)
                {
                    return;
                }

                unit.Add(message.Value);
            } while (message.Value.Type is not ((byte)'S' or (byte)'Q' or (byte)'X'));

            if (message.Value.Type == (byte)'X')
            {
                return;
            }

            await respond(unit, index++);
        }
    }

    // Answers a simple Query (the state reset) with a CommandComplete, and a pipeline with the given bytes.
    private static Task AnswerAsync(
        ScriptedSession session,
        List<ReceivedMessage> unit,
        byte[] pipelineAnswer,
        CancellationToken cancellation
    ) =>
        session.SendRawAsync(
            unit[^1].Type == (byte)'Q'
                ? Backend.Join(Backend.Message('C', Backend.CString("RESET")), Ready('I'))
                : pipelineAnswer,
            cancellation
        );

    private static async Task ReadThroughAsync(ScriptedSession session, char type, CancellationToken cancellation)
    {
        ReceivedMessage? message;
        do
        {
            message = await session.ReadMessageAsync(cancellation);
        } while (message is { } m && m.Type != (byte)type);
    }

    private static byte[] StartupBytes() => Backend.Join(Backend.Int32(8), Backend.Int32(196608));

    private static byte[] ParameterStatus(string name, string value) =>
        Backend.Message('S', Backend.CString(name), Backend.CString(value));

    // The extended-protocol answer of a one-column int4 SELECT with the given rows, then ReadyForQuery.
    private static byte[] Selected(char status, params int[] values) =>
        Backend.Join(
            Backend.Message('1'),
            Backend.Message('2'),
            Backend.Message('T', Backend.Int16(1), Backend.Column("a", Int4, 4)),
            Backend.Join([
                .. (values.Length == 0 ? [7] : values).Select(v =>
                    Backend.Message('D', Backend.Int16(1), Backend.Int32(4), Backend.Int32(v))
                ),
            ]),
            Backend.Message('C', Backend.CString("SELECT 1")),
            Ready(status)
        );

    private static byte[] Preparing(char status) =>
        Backend.Join(
            Backend.Message('1'),
            Backend.Message('t', Backend.Int16(0)),
            Backend.Message('T', Backend.Int16(1), Backend.Column("a", Int4, 4)),
            Backend.Message('2'),
            Backend.Message('D', Backend.Int16(1), Backend.Int32(4), Backend.Int32(7)),
            Backend.Message('C', Backend.CString("SELECT 1")),
            Ready(status)
        );

    // A row, its CommandComplete, then an error and ReadyForQuery: what a deferred constraint's commit-time failure looks like.
    private static byte[] StatementsEndError() =>
        Backend.Join(
            Backend.Message('1'),
            Backend.Message('2'),
            Backend.Message('T', Backend.Int16(1), Backend.Column("a", Int4, 4)),
            Backend.Message('D', Backend.Int16(1), Backend.Int32(4), Backend.Int32(1)),
            Backend.Message('C', Backend.CString("SELECT 1")),
            Error("23505", "duplicate key value violates unique constraint"),
            Ready('I')
        );

    // The extended-protocol BEGIN's answer: ParseComplete, BindComplete, CommandComplete.
    private static byte[] Begun() =>
        Backend.Join(Backend.Message('1'), Backend.Message('2'), Backend.Message('C', Backend.CString("BEGIN")));

    private static byte[] Ready(char status) => Backend.Message('Z', [(byte)status]);

    private static byte[] Error(string code, string message = "failed", string severity = "ERROR") =>
        Backend.Message(
            'E',
            Backend.Fields(
                ('S', severity),
                ('V', severity.StartsWith("FATAL", StringComparison.Ordinal) ? "FATAL" : "ERROR"),
                ('C', code),
                ('M', message)
            )
        );

    private static List<(char Type, byte[] Body)> Messages(byte[] write)
    {
        var messages = new List<(char Type, byte[] Body)>();
        for (int at = 0; at < write.Length; )
        {
            int length = 1 + BinaryPrimitives.ReadInt32BigEndian(write.AsSpan(at + 1));
            messages.Add(((char)write[at], write.AsSpan(at + 5, length - 5).ToArray()));
            at += length;
        }

        return messages;
    }

    // The statement text of a Parse body, after its statement name.
    private static string ParseText(byte[] body)
    {
        int start = Array.IndexOf(body, (byte)0) + 1;
        return Encoding.UTF8.GetString(body, start, Array.IndexOf(body, (byte)0, start) - start);
    }

    private static readonly SearchValues<char> ForbiddenSet = SearchValues.Create([
        '\r',
        '\n',
        '\u2028',
        '\u2029',
        '\u202A',
        '\u202B',
        '\u202C',
        '\u202D',
        '\u202E',
        '\u2066',
        '\u2067',
        '\u2068',
        '\u2069',
    ]);

    private static void AssertNoForbidden(string text)
    {
        int at = text.AsSpan().IndexOfAny(ForbiddenSet);
        Assert.True(at < 0, $"U+{(int)text[Math.Max(at, 0)]:X4} at {at} in: {text}");
    }

    private static void AssertNoForbidden(IEnumerable<string> lines)
    {
        foreach (string line in lines)
        {
            AssertNoForbidden(line);
        }
    }

    private static async Task<(int Exit, string Output)> RunTestsAsync(string assembly, string className, bool invariant)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(assembly)!,
        };
        start.ArgumentList.Add(assembly);
        start.ArgumentList.Add("--filter-class");
        start.ArgumentList.Add(className);
        start.Environment["DOTNET_SYSTEM_GLOBALIZATION_INVARIANT"] = invariant ? "1" : "0";
        start.Environment.Remove("DARKRAISE_DATA_SERVERS");
        using Process process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> errors = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        return (process.ExitCode, await output + await errors);
    }

    // Runs `dotnet <arguments>` with the given environment changes (a null value removes the variable), five-minute bound.
    private static async Task<(int Exit, string Output)> RunAsync(
        string[] arguments,
        IReadOnlyDictionary<string, string?> environment
    )
    {
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = AppContext.BaseDirectory,
        };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        foreach ((string name, string? value) in environment)
        {
            if (value is null)
            {
                start.Environment.Remove(name);
            }
            else
            {
                start.Environment[name] = value;
            }
        }

        using Process process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> errors = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        return (process.ExitCode, await output + await errors);
    }

    private static int Count(string output, string label)
    {
        Match match = Regex.Match(output, $@"{label}:\s*(\d+)");
        Assert.True(match.Success, $"no '{label}' count in: {output}");
        return int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
    }
}

internal sealed class SweepLogger : ISimpleLogger
{
    private readonly ConcurrentQueue<string> _lines = new();

    public string CategoryName => "qa-sweep";

    public IReadOnlyList<string> Lines => [.. _lines];

    public string Text => string.Join("\u0001", _lines);

    public bool IsEnabled(LogLevel level) => true;

    public void Log(LogLevel level, string message, Exception? exception = null) => _lines.Enqueue($"{level}: {message}");

    public void Log(LogLevel level, string message, IReadOnlyList<LogEventProperty> properties, Exception? exception = null) =>
        _lines.Enqueue($"{level}: {message}");

    public void Log(LogEvent logEvent) => _lines.Enqueue($"{logEvent.Level}: {logEvent.RenderedMessage}");
}
