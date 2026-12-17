using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;

namespace Darkraise.Tests.Data.Drivers.Postgres;

public sealed class CancellationTests
{
    private const int CancelCode = 80877102;
    private const int Int4 = 23;
    private static readonly byte[] Key = [1, 2, 3, 4];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Timeout_sends_cancel_to_the_same_endpoint(bool mayCommitUnseen)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var cancels = new ConcurrentQueue<(int ProcessId, byte[] Key)>();
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                if (await OpenAsync(session, () => 42, cancellation) is { } cancel)
                {
                    cancels.Enqueue(cancel);
                    cancelled.TrySetResult();
                    await session.CloseAsync();
                    return;
                }

                await ReadPipelineAsync(session, cancellation);
                await cancelled.Task.WaitAsync(cancellation);
                await session.SendRawAsync(Backend.Join(Error("57014"), Ready('I')), cancellation);
                await ReadPipelineAsync(session, cancellation);
                await session.SendRawAsync(Selected(2), cancellation);
                await session.ReadMessageAsync(cancellation);
            }
        );

        PostgresSourceOptions options = Options(server.Port);
        options.Host = "db.invalid";
        int resolves = 0;
        await using var source = new PostgresSource(options)
        {
            // A second resolution would answer an address nothing listens on.
            Resolver = (_, _) =>
                Task.FromResult(
                    Interlocked.Increment(ref resolves) == 1 ? new[] { IPAddress.Loopback } : [IPAddress.IPv6Loopback]
                ),
        };
        await using DatabaseConnection connection = await source.OpenConnectionAsync(timeout.Token);
        DatabaseCommand command = connection.CreateCommand("SELECT pg_sleep(10)");
        if (mayCommitUnseen)
        {
            command.MayCommitUnseen();
        }

        command.Timeout = TimeSpan.FromMilliseconds(200);
        DatabaseTimeoutException failure = await Assert.ThrowsAsync<DatabaseTimeoutException>(() =>
            command.ExecuteAsync(timeout.Token).AsTask()
        );

        Assert.False(failure.IsTransient);
        Assert.Equal(mayCommitUnseen, failure.OutcomeUnknown);
        Assert.Equal("57014", Assert.IsType<DatabaseServerException>(failure.InnerException).SqlState);
        (int processId, byte[] key) = Assert.Single(cancels);
        Assert.Equal(1, resolves);
        Assert.Equal(42, processId);
        Assert.Equal(Key, key);
        Assert.Equal(2, await ValueAsync(connection, timeout.Token));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_cancel_answering_the_pipelined_begin_is_a_timeout(bool byTimeout)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                if (await OpenAsync(session, () => 42, cancellation) is not null)
                {
                    cancelled.TrySetResult();
                    await session.CloseAsync();
                    return;
                }

                await ReadPipelineAsync(session, cancellation);
                await cancelled.Task.WaitAsync(cancellation);
                await session.SendRawAsync(Backend.Join(Error("57014"), Ready('I')), cancellation);
                await ReadPipelineAsync(session, cancellation);
                await session.SendRawAsync(Selected(2), cancellation);
                await session.ReadMessageAsync(cancellation);
            }
        );

        await using var source = new PostgresSource(Options(server.Port));
        await using DatabaseConnection connection = await source.OpenConnectionAsync(timeout.Token);
        DatabaseTransaction transaction = await connection.BeginTransactionAsync(
            System.Data.IsolationLevel.ReadCommitted,
            timeout.Token
        );
        DatabaseCommand command = connection.CreateCommand("SELECT pg_sleep(10)");
        if (byTimeout)
        {
            command.Timeout = TimeSpan.FromMilliseconds(200);
            DatabaseTimeoutException failure = await Assert.ThrowsAsync<DatabaseTimeoutException>(() =>
                command.ExecuteAsync(timeout.Token).AsTask()
            );
            Assert.Equal("57014", Assert.IsType<DatabaseServerException>(failure.InnerException).SqlState);
        }
        else
        {
            using var caller = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
            caller.CancelAfter(TimeSpan.FromMilliseconds(200));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => command.ExecuteAsync(caller.Token).AsTask());
        }

        Assert.False(((PostgresConnection)connection).IsBroken);
        await transaction.RollbackAsync(timeout.Token);
        Assert.Equal(2, await ValueAsync(connection, timeout.Token));
    }

    [Fact]
    public async Task A_command_completing_despite_cancel_closes_its_connection()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var answered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                if (await OpenAsync(session, () => 7, cancellation) is not null)
                {
                    await session.CloseAsync();
                    return;
                }

                await ReadPipelineAsync(session, cancellation);
                await Task.Delay(400, cancellation);
                await session.SendRawAsync(Selected(5), cancellation);
                answered.TrySetResult();
                await session.ReadMessageAsync(cancellation);
            }
        );

        PostgresSourceOptions options = Options(server.Port);
        options.BeforeCancelSend = async token =>
        {
            await answered.Task.WaitAsync(token);
            await Task.Delay(200, token);
        };
        await using var source = new PostgresSource(options);
        await using DatabaseConnection connection = await source.OpenConnectionAsync(timeout.Token);
        DatabaseCommand command = connection.CreateCommand("SELECT a");
        command.Timeout = TimeSpan.FromMilliseconds(200);

        await using (RowReader reader = await command.ExecuteReaderAsync(timeout.Token))
        {
            Assert.True(await reader.ReadAsync(timeout.Token));
            Assert.Equal(5, reader.GetInt32(0));
            Assert.False(await reader.ReadAsync(timeout.Token));
        }

        Assert.True(((PostgresConnection)connection).IsBroken);
        await Assert.ThrowsAsync<DatabaseConnectionException>(() => ValueAsync(connection, timeout.Token));
    }

    [Fact]
    public async Task No_ready_within_cancellation_timeout_breaks()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                if (await OpenAsync(session, () => 9, cancellation) is not null)
                {
                    await session.CloseAsync();
                    return;
                }

                await ReadPipelineAsync(session, cancellation);
                await session.ReadMessageAsync(cancellation);
            }
        );

        PostgresSourceOptions options = Options(server.Port);
        options.CancellationTimeout = TimeSpan.FromMilliseconds(300);
        await using var source = new PostgresSource(options);

        await using (DatabaseConnection connection = await source.OpenConnectionAsync(timeout.Token))
        {
            DatabaseCommand command = connection.CreateCommand("SELECT pg_sleep(10)");
            command.Timeout = TimeSpan.FromMilliseconds(200);
            var clock = Stopwatch.StartNew();
            DatabaseTimeoutException failure = await Assert.ThrowsAsync<DatabaseTimeoutException>(() =>
                command.ExecuteAsync(timeout.Token).AsTask()
            );
            Assert.True(clock.Elapsed >= TimeSpan.FromMilliseconds(450), clock.Elapsed.ToString());
            Assert.True(failure.OutcomeUnknown);
            Assert.False(failure.IsTransient);
            Assert.True(((PostgresConnection)connection).IsBroken);
        }

        await using (DatabaseConnection connection = await source.OpenConnectionAsync(timeout.Token))
        {
            DatabaseCommand command = connection.CreateCommand("SELECT pg_sleep(10)");
            command.Timeout = TimeSpan.Zero;
            using var token = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
            token.CancelAfter(200);
            OperationCanceledException failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                command.ExecuteAsync(token.Token).AsTask()
            );
            var inner = Assert.IsType<DatabaseConnectionException>(failure.InnerException);
            Assert.True(inner.OutcomeUnknown);
            Assert.Equal(token.Token, failure.CancellationToken);
            Assert.True(((PostgresConnection)connection).IsBroken);
        }
    }

    [Fact]
    public async Task A_faulted_cancel_send_still_breaks_after_cancellation_timeout()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await OpenAsync(session, () => 11, cancellation);
                await ReadPipelineAsync(session, cancellation);
                await session.ReadMessageAsync(cancellation);
            }
        );

        PostgresSourceOptions options = Options(server.Port);
        options.CancellationTimeout = TimeSpan.FromMilliseconds(300);
        options.BeforeCancelSend = _ => throw new InvalidOperationException("seam failure");
        await using var source = new PostgresSource(options);
        await using DatabaseConnection connection = await source.OpenConnectionAsync(timeout.Token);
        DatabaseCommand command = connection.CreateCommand("SELECT pg_sleep(10)");
        command.Timeout = TimeSpan.FromMilliseconds(200);
        DatabaseTimeoutException failure = await Assert.ThrowsAsync<DatabaseTimeoutException>(() =>
            command.ExecuteAsync(timeout.Token).AsTask()
        );

        Assert.True(failure.OutcomeUnknown);
        Assert.True(((PostgresConnection)connection).IsBroken);
    }

    [Fact]
    public async Task No_cancel_after_the_command_ended()
    {
        const int commands = 1000;
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var cancels = new ConcurrentQueue<int>();
        int next = 0;
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                if (await OpenAsync(session, () => Interlocked.Increment(ref next), cancellation) is { } cancel)
                {
                    cancels.Enqueue(cancel.ProcessId);
                    await session.CloseAsync();
                    return;
                }

                await ReadPipelineAsync(session, cancellation);
                await Task.Delay(2, cancellation);
                await session.SendRawAsync(Selected(1), cancellation);
                await session.ReadMessageAsync(cancellation);
            }
        );

        await using var source = new PostgresSource(Options(server.Port));
        var closedAfter = new bool[commands + 1];
        for (int i = 1; i <= commands; i++)
        {
            await using DatabaseConnection connection = await source.OpenConnectionAsync(timeout.Token);
            DatabaseCommand command = connection.CreateCommand("SELECT a");
            command.Timeout = TimeSpan.FromMilliseconds(2);
            Assert.Equal(1L, await command.ExecuteAsync(timeout.Token));
            closedAfter[i] = ((PostgresConnection)connection).IsBroken;
        }

        await Task.Delay(500, timeout.Token);
        foreach (int processId in cancels)
        {
            Assert.True(closedAfter[processId], $"a cancel reached connection {processId}, which stayed open");
        }

        Assert.True(!cancels.IsEmpty || closedAfter.Any(c => c), "no command's timeout fired; the race was not exercised");
    }

    [Fact]
    public async Task Timeout_bounds_each_wait_not_caller_pauses()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        int cancels = 0;
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                if (await OpenAsync(session, () => 3, cancellation) is not null)
                {
                    Interlocked.Increment(ref cancels);
                    await session.CloseAsync();
                    return;
                }

                await ReadPipelineAsync(session, cancellation);
                await session.SendRawAsync(Selected(1, 2, 3), cancellation);
                await session.ReadMessageAsync(cancellation);
            }
        );

        await using var source = new PostgresSource(Options(server.Port));
        await using DatabaseConnection connection = await source.OpenConnectionAsync(timeout.Token);
        DatabaseCommand command = connection.CreateCommand("SELECT a");
        command.Timeout = TimeSpan.FromSeconds(1);
        var values = new List<int>();
        await using (RowReader reader = await command.ExecuteReaderAsync(timeout.Token))
        {
            while (await reader.ReadAsync(timeout.Token))
            {
                values.Add(reader.GetInt32(0));
                await Task.Delay(TimeSpan.FromSeconds(2), timeout.Token);
            }
        }

        Assert.Equal([1, 2, 3], values);
        Assert.Equal(0, Volatile.Read(ref cancels));
        Assert.False(((PostgresConnection)connection).IsBroken);
    }

    [Fact]
    public async Task A_stale_timer_callback_does_not_cancel_a_wait_without_timeout()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                if (await OpenAsync(session, () => 4, cancellation) is not null)
                {
                    await session.CloseAsync();
                    return;
                }

                await session.ReadMessageAsync(cancellation);
            }
        );
        var hooked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        PostgresSourceOptions options = Options(server.Port);
        options.BeforeCancelSend = _ =>
        {
            hooked.TrySetResult();
            return Task.CompletedTask;
        };
        await using var source = new PostgresSource(options);
        await using DatabaseConnection connection = await source.OpenConnectionAsync(timeout.Token);
        CommandCancellation cancellation = ((PostgresConnection)connection).Cancellation;

        cancellation.Begin(TimeSpan.FromMilliseconds(10));
        cancellation.Arm(CancellationToken.None);
        cancellation.Disarm();
        await Task.Delay(20, timeout.Token);
        cancellation.Begin(Timeout.InfiniteTimeSpan);
        cancellation.Arm(CancellationToken.None);
        // A callback the first wait's timer queued before Disarm stopped it, running during the second wait.
        cancellation.OnTimer();
        cancellation.Disarm();

        Task first = await Task.WhenAny(hooked.Task, Task.Delay(500, timeout.Token));
        Assert.NotSame(hooked.Task, first);
    }

    [Fact]
    public async Task A_cancelled_token_stops_a_read_served_from_the_buffer()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        int cancels = 0;
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                if (await OpenAsync(session, () => 6, cancellation) is not null)
                {
                    Interlocked.Increment(ref cancels);
                    await session.CloseAsync();
                    return;
                }

                await ReadPipelineAsync(session, cancellation);
                await session.SendRawAsync(Selected(1, 2, 3), cancellation);
                await ReadPipelineAsync(session, cancellation);
                await session.SendRawAsync(Selected(2), cancellation);
                await session.ReadMessageAsync(cancellation);
            }
        );

        await using var source = new PostgresSource(Options(server.Port));
        await using DatabaseConnection connection = await source.OpenConnectionAsync(timeout.Token);
        using var caller = new CancellationTokenSource();
        await using (RowReader reader = await connection.CreateCommand("SELECT a").ExecuteReaderAsync(timeout.Token))
        {
            Assert.True(await reader.ReadAsync(caller.Token));
            Assert.Equal(1, reader.GetInt32(0));
            await caller.CancelAsync();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.ReadAsync(caller.Token).AsTask());
        }

        Assert.Equal(2, await ValueAsync(connection, timeout.Token));
        Assert.Equal(0, Volatile.Read(ref cancels));
        Assert.False(((PostgresConnection)connection).IsBroken);
    }

    [Fact]
    public async Task A_cancelled_token_with_nothing_buffered_cancels_at_once()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        int cancels = 0;
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                if (await OpenAsync(session, () => 8, cancellation) is not null)
                {
                    Interlocked.Increment(ref cancels);
                    cancelled.TrySetResult();
                    await session.CloseAsync();
                    return;
                }

                await ReadPipelineAsync(session, cancellation);
                await session.SendRawAsync(
                    Backend.Join(
                        Backend.Message('1'),
                        Backend.Message('2'),
                        Backend.Message('T', Backend.Int16(1), Backend.Column("a", Int4, 4)),
                        Backend.Message('D', Backend.Int16(1), Backend.Int32(4), Backend.Int32(1))
                    ),
                    cancellation
                );
                await cancelled.Task.WaitAsync(cancellation);
                await session.SendRawAsync(Backend.Join(Error("57014"), Ready('I')), cancellation);
                await ReadPipelineAsync(session, cancellation);
                await session.SendRawAsync(Selected(1), cancellation);
                await session.ReadMessageAsync(cancellation);
            }
        );

        PostgresSourceOptions options = Options(server.Port);
        options.CancellationTimeout = TimeSpan.FromSeconds(10);
        await using var source = new PostgresSource(options);
        await using DatabaseConnection connection = await source.OpenConnectionAsync(timeout.Token);
        DatabaseCommand command = connection.CreateCommand("SELECT a");
        command.Timeout = TimeSpan.Zero;
        using var caller = new CancellationTokenSource();
        RowReader reader = await command.ExecuteReaderAsync(timeout.Token);
        Assert.True(await reader.ReadAsync(caller.Token));
        await caller.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.ReadAsync(caller.Token).AsTask());
        var clock = Stopwatch.StartNew();
        await reader.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(20), timeout.Token);

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"the reader was disposed after {clock.Elapsed}");
        Assert.Equal(1, Volatile.Read(ref cancels));
        await using RowReader next = await connection.CreateCommand("SELECT 1").ExecuteReaderAsync(timeout.Token);
        Assert.True(await next.ReadAsync(timeout.Token));
        Assert.Equal(1, next.GetInt32(0));
    }

    [Fact]
    public async Task A_cancelled_token_with_a_row_on_the_socket_cancels_at_once()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        int cancels = 0;
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondSent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                if (await OpenAsync(session, () => 9, cancellation) is not null)
                {
                    Interlocked.Increment(ref cancels);
                    cancelled.TrySetResult();
                    await session.CloseAsync();
                    return;
                }

                await ReadPipelineAsync(session, cancellation);
                await session.SendRawAsync(
                    Backend.Join(
                        Backend.Message('1'),
                        Backend.Message('2'),
                        Backend.Message('T', Backend.Int16(1), Backend.Column("a", Int4, 4)),
                        DataRow(1)
                    ),
                    cancellation
                );
                await firstRead.Task.WaitAsync(cancellation);
                await session.SendRawAsync(DataRow(2), cancellation);
                secondSent.TrySetResult();
                await cancelled.Task.WaitAsync(cancellation);
                await session.SendRawAsync(Backend.Join(Error("57014"), Ready('I')), cancellation);
                await ReadPipelineAsync(session, cancellation);
                await session.SendRawAsync(Selected(1), cancellation);
                await session.ReadMessageAsync(cancellation);
            }
        );

        PostgresSourceOptions options = Options(server.Port);
        options.CancellationTimeout = TimeSpan.FromSeconds(10);
        await using var source = new PostgresSource(options);
        await using DatabaseConnection connection = await source.OpenConnectionAsync(timeout.Token);
        DatabaseCommand command = connection.CreateCommand("SELECT a");
        command.Timeout = TimeSpan.Zero;
        using var caller = new CancellationTokenSource();
        RowReader reader = await command.ExecuteReaderAsync(timeout.Token);
        Assert.True(await reader.ReadAsync(caller.Token));
        firstRead.TrySetResult();
        await secondSent.Task.WaitAsync(timeout.Token);
        // The second row is on the socket, not in the driver's buffer.
        await Task.Delay(100, timeout.Token);
        await caller.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.ReadAsync(caller.Token).AsTask());
        var clock = Stopwatch.StartNew();
        await reader.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(20), timeout.Token);

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"the reader was disposed after {clock.Elapsed}");
        Assert.Equal(1, Volatile.Read(ref cancels));
        await using RowReader next = await connection.CreateCommand("SELECT 1").ExecuteReaderAsync(timeout.Token);
        Assert.True(await next.ReadAsync(timeout.Token));
        Assert.Equal(1, next.GetInt32(0));
    }

    [Fact]
    public async Task A_cancelled_token_after_the_last_result_sends_no_cancel()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        int cancels = 0;
        var refused = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                if (await OpenAsync(session, () => 10, cancellation) is not null)
                {
                    Interlocked.Increment(ref cancels);
                    await session.CloseAsync();
                    return;
                }

                await ReadPipelineAsync(session, cancellation);
                await session.SendRawAsync(
                    Backend.Join(
                        Backend.Message('1'),
                        Backend.Message('2'),
                        Backend.Message('T', Backend.Int16(1), Backend.Column("a", Int4, 4)),
                        DataRow(1),
                        Backend.Message('C', Backend.CString("SELECT 1"))
                    ),
                    cancellation
                );
                await refused.Task.WaitAsync(cancellation);
                // A cancel the driver sent would arrive on its own connection before this.
                await Task.Delay(200, cancellation);
                await session.SendRawAsync(Ready('I'), cancellation);
                await ReadPipelineAsync(session, cancellation);
                await session.SendRawAsync(Selected(2), cancellation);
                await session.ReadMessageAsync(cancellation);
            }
        );

        PostgresSourceOptions options = Options(server.Port);
        options.CancellationTimeout = TimeSpan.FromSeconds(10);
        await using var source = new PostgresSource(options);
        await using DatabaseConnection connection = await source.OpenConnectionAsync(timeout.Token);
        DatabaseCommand command = connection.CreateCommand("SELECT a");
        command.Timeout = TimeSpan.Zero;
        using var caller = new CancellationTokenSource();
        RowReader reader = await command.ExecuteReaderAsync(timeout.Token);
        Assert.True(await reader.ReadAsync(caller.Token));
        Assert.False(await reader.ReadAsync(caller.Token));
        await caller.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.ReadAsync(caller.Token).AsTask());
        refused.TrySetResult();
        await reader.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5), timeout.Token);

        Assert.Equal(0, Volatile.Read(ref cancels));
        Assert.False(((PostgresConnection)connection).IsBroken);
        Assert.Equal(2, await ValueAsync(connection, timeout.Token));
    }

    // The server answers the timed-out step's cancel, which leaves it undone: the next script sends it again.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_timed_out_step_stays_pending(bool begin)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var queries = new ConcurrentQueue<string>();
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        char status = begin ? 'T' : 'I';
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                if (await OpenAsync(session, () => 11, cancellation) is not null)
                {
                    cancelled.TrySetResult();
                    await session.CloseAsync();
                    return;
                }

                async Task AnswerAsync(params byte[][] answer)
                {
                    ReceivedMessage query = (await session.ReadMessageAsync(cancellation))!.Value;
                    queries.Enqueue(
                        query.Type == (byte)'Q'
                            ? Encoding.UTF8.GetString(query.Body.AsSpan(0, query.Body.Length - 1))
                            : $"message {(char)query.Type}"
                    );
                    if (answer.Length == 0)
                    {
                        await cancelled.Task.WaitAsync(cancellation);
                        answer = [Error("57014"), Ready('I')];
                    }

                    await session.SendRawAsync(Backend.Join(answer), cancellation);
                }

                if (!begin)
                {
                    await AnswerAsync(Tag("SELECT 0"), Ready('I'));
                }

                await AnswerAsync();
                await AnswerAsync(Tag(begin ? "BEGIN" : "SET"), Ready(status));
                await AnswerAsync(Tag("DELETE 4"), Ready(status));
                if (begin)
                {
                    await AnswerAsync(Tag("ROLLBACK"), Ready('I'));
                }

                await session.ReadMessageAsync(cancellation);
            }
        );

        PostgresSourceOptions options = Options(server.Port);
        options.CancellationTimeout = TimeSpan.FromSeconds(10);
        await using var source = new PostgresSource(options);
        await using DatabaseConnection opened = await source.OpenConnectionAsync(timeout.Token);
        var connection = (PostgresConnection)opened;
        DatabaseTransaction? transaction = null;
        if (begin)
        {
            transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, timeout.Token);
        }
        else
        {
            await connection.ExecuteScriptAsync("SELECT 0", timeout.Token);
            Assert.True(await connection.ReturnToIdleAsync());
        }

        connection.Options.CommandTimeout = TimeSpan.FromMilliseconds(200);
        await Assert.ThrowsAsync<DatabaseTimeoutException>(() =>
            connection.ExecuteScriptAsync("DELETE FROM t", timeout.Token).AsTask()
        );
        connection.Options.CommandTimeout = TimeSpan.Zero;

        Assert.False(connection.IsBroken);
        Assert.Equal(4, await connection.ExecuteScriptAsync("DELETE FROM t", timeout.Token));
        if (transaction is not null)
        {
            await transaction.RollbackAsync(timeout.Token);
        }

        string[] sent = [.. queries.Where(q => q is not ("SELECT 0" or "ROLLBACK"))];
        Assert.Equal(3, sent.Length);
        Assert.StartsWith(begin ? "BEGIN" : "SET SESSION AUTHORIZATION DEFAULT", sent[0], StringComparison.Ordinal);
        Assert.Equal(sent[0], sent[1]);
        Assert.Equal("DELETE FROM t", sent[2]);
    }

    // The step completes although its cancel went out, which closes the connection: the script behind it never runs.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_step_that_completes_after_its_timeout_leaves_the_script_unsent(bool begin)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var queries = new ConcurrentQueue<string>();
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                if (await OpenAsync(session, () => 11, cancellation) is not null)
                {
                    cancelled.TrySetResult();
                    await session.CloseAsync();
                    return;
                }

                if (!begin)
                {
                    await session.ReadMessageAsync(cancellation);
                    await session.SendRawAsync(Backend.Join(Tag("SELECT 0"), Ready('I')), cancellation);
                }

                await session.ReadMessageAsync(cancellation);
                await cancelled.Task.WaitAsync(cancellation);
                await session.SendRawAsync(Backend.Join(Tag(begin ? "BEGIN" : "SET"), Ready(begin ? 'T' : 'I')), cancellation);
                while (await session.ReadMessageAsync(cancellation) is { } message)
                {
                    queries.Enqueue($"message {(char)message.Type}");
                }
            }
        );

        PostgresSourceOptions options = Options(server.Port);
        options.CancellationTimeout = TimeSpan.FromSeconds(20);
        await using var source = new PostgresSource(options);
        await using DatabaseConnection opened = await source.OpenConnectionAsync(timeout.Token);
        var connection = (PostgresConnection)opened;
        if (begin)
        {
            await connection.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, timeout.Token);
        }
        else
        {
            await connection.ExecuteScriptAsync("SELECT 0", timeout.Token);
            Assert.True(await connection.ReturnToIdleAsync());
        }

        connection.Options.CommandTimeout = TimeSpan.FromMilliseconds(200);
        DatabaseTimeoutException unsent = await Assert.ThrowsAsync<DatabaseTimeoutException>(() =>
            connection.ExecuteScriptAsync("DELETE FROM t", timeout.Token).AsTask()
        );

        Assert.Contains("script was not sent", unsent.Message, StringComparison.Ordinal);
        Assert.True(unsent.IsTransient);
        Assert.False(unsent.OutcomeUnknown);
        Assert.True(connection.IsBroken);
        Assert.DoesNotContain("message Q", queries);
    }

    private static byte[] Tag(string tag) => Backend.Message('C', Backend.CString(tag));

    // Answers a startup with AuthenticationOk, BackendKeyData and ReadyForQuery; returns a CancelRequest's contents.
    private static async Task<(int ProcessId, byte[] Key)?> OpenAsync(
        ScriptedSession session,
        Func<int> processId,
        CancellationToken cancellation
    )
    {
        ReceivedMessage? startup = await session.ReadStartupAsync(cancellation);
        byte[] body = startup!.Value.Body;
        if (BinaryPrimitives.ReadInt32BigEndian(body) == CancelCode)
        {
            return (BinaryPrimitives.ReadInt32BigEndian(body.AsSpan(4)), body[8..]);
        }

        await session.SendAuthenticationOkAsync(cancellation);
        await session.SendAsync((byte)'K', Backend.Join(Backend.Int32(processId()), Key), cancellation);
        await session.SendReadyForQueryAsync((byte)'I', cancellation);
        return null;
    }

    private static async Task ReadPipelineAsync(ScriptedSession session, CancellationToken cancellation)
    {
        ReceivedMessage? message;
        do
        {
            message = await session.ReadMessageAsync(cancellation);
        } while (message is { Type: not (byte)'S' });
    }

    private static async Task<int> ValueAsync(DatabaseConnection connection, CancellationToken cancellation)
    {
        await using RowReader reader = await connection.CreateCommand("SELECT 2").ExecuteReaderAsync(cancellation);
        Assert.True(await reader.ReadAsync(cancellation));
        return reader.GetInt32(0);
    }

    private static PostgresSourceOptions Options(int port) =>
        new()
        {
            Host = "127.0.0.1",
            Port = port,
            Username = "user",
            SslMode = PostgresSslMode.Disable,
            MaxAutoPrepare = 0,
            // These tests inspect the connection itself, which only an unpooled source hands out.
            Pooling = false,
        };

    private static byte[] Selected(params int[] values) =>
        Backend.Join([
            Backend.Message('1'),
            Backend.Message('2'),
            Backend.Message('T', Backend.Int16(1), Backend.Column("a", Int4, 4)),
            .. values.Select(v => Backend.Message('D', Backend.Int16(1), Backend.Int32(4), Backend.Int32(v))),
            Backend.Message('C', Backend.CString($"SELECT {values.Length}")),
            Ready('I'),
        ]);

    private static byte[] DataRow(int value) => Backend.Message('D', Backend.Int16(1), Backend.Int32(4), Backend.Int32(value));

    private static byte[] Ready(char status) => Backend.Message('Z', [(byte)status]);

    private static byte[] Error(string code) =>
        Backend.Message(
            'E',
            Backend.Fields(('S', "ERROR"), ('V', "ERROR"), ('C', code), ('M', "canceling statement due to user request"))
        );
}
