using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;
using Darkraise.Data.Drivers.MySql.Protocol;
using Darkraise.Logging;
using Xunit;

namespace Darkraise.Tests.Data.Drivers.MySql;

public sealed class CancellationTests
{
    private const byte ComQuery = 0x03;

    // The connection id the scripted handshake announces.
    private const uint ConnectionId = 77;

    public enum Outcome
    {
        Interrupted,
        Completes,
        NoAnswer,
    }

    [Theory]
    [InlineData(Outcome.Interrupted, false)]
    [InlineData(Outcome.Interrupted, false, true)]
    [InlineData(Outcome.Interrupted, true)]
    [InlineData(Outcome.Completes, false)]
    [InlineData(Outcome.Completes, true)]
    [InlineData(Outcome.NoAnswer, false)]
    [InlineData(Outcome.NoAnswer, true)]
    public async Task Kill_outcomes(Outcome outcome, bool byToken, bool mayCommitUnseen = false)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var killed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        int sessions = 0;
        await using MySqlScriptedServer server = await MySqlScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.AcceptLoginAsync(cancellationToken: cancellation);
                if (Interlocked.Increment(ref sessions) > 1)
                {
                    await AnswerKillAsync(session, killed, cancellation);
                    return;
                }

                await session.ReadPacketAsync(cancellation);
                await killed.Task.WaitAsync(cancellation);
                switch (outcome)
                {
                    case Outcome.Interrupted:
                        await session.SendErrAsync(1317, "70100", "Query execution was interrupted", cancellation);
                        await session.ReadPacketAsync(cancellation);
                        await session.SendTextResultSetAsync(
                            ["1"],
                            [
                                ["1"],
                            ],
                            cancellationToken: cancellation
                        );
                        break;
                    case Outcome.Completes:
                        await session.SendTextResultSetAsync(
                            ["SLEEP(10)"],
                            [
                                ["1"],
                            ],
                            cancellationToken: cancellation
                        );
                        break;
                }

                // NoAnswer never answers; every outcome waits here for the client to quit or drop the socket.
                await session.ReadPacketAsync(cancellation);
            }
        );

        // The Cancellation Timeout bounds the kill connection's open and login as well as the wait after the kill, so
        // 500 ms failed on a loaded host with the kill never sent. An outcome that answers once the kill arrives ends on
        // that event, so its bound only has to outlast the load; NoAnswer has to see the bound expire after the kill.
        MySqlSourceOptions options = Options(server.Port);
        options.CancellationTimeout = outcome == Outcome.NoAnswer ? TimeSpan.FromSeconds(5) : TimeSpan.FromSeconds(20);
        await using var source = new MySqlSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(timeout.Token);
        await using (connection)
        {
            DatabaseCommand command = connection.CreateCommand("SELECT 1 FROM probe_one WHERE SLEEP(10) = 0");
            if (mayCommitUnseen)
            {
                command.MayCommitUnseen();
            }

            using var cancel = new CancellationTokenSource();
            if (byToken)
            {
                cancel.CancelAfter(TimeSpan.FromMilliseconds(200));
            }
            else
            {
                command.Timeout = TimeSpan.FromMilliseconds(200);
            }

            Task<RowReader> run = command.ExecuteReaderAsync(cancel.Token).AsTask().WaitAsync(timeout.Token);
            switch (outcome)
            {
                case Outcome.Interrupted:
                    if (byToken)
                    {
                        await Assert.ThrowsAsync<OperationCanceledException>(() => run);
                    }
                    else
                    {
                        DatabaseTimeoutException e = await Assert.ThrowsAsync<DatabaseTimeoutException>(() => run);
                        Assert.False(e.IsTransient);
                        Assert.Equal(mayCommitUnseen, e.OutcomeUnknown);
                    }

                    Assert.Equal(["1"], await ReadAllAsync(connection.CreateCommand("SELECT 1"), timeout.Token));
                    break;
                case Outcome.Completes:
                    await using (RowReader reader = await run)
                    {
                        Assert.True(await reader.ReadAsync(timeout.Token));
                        Assert.Equal("1", reader.GetString(0));
                        Assert.False(await reader.ReadAsync(timeout.Token));
                    }

                    // The kill may still land, so the connection is closed behind the command.
                    await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
                        await connection.CreateCommand("SELECT 1").ExecuteAsync(timeout.Token)
                    );
                    break;
                case Outcome.NoAnswer:
                    if (byToken)
                    {
                        OperationCanceledException e = await Assert.ThrowsAsync<OperationCanceledException>(() => run);
                        DatabaseConnectionException inner = Assert.IsType<DatabaseConnectionException>(e.InnerException);
                        Assert.True(inner.OutcomeUnknown);
                    }
                    else
                    {
                        DatabaseTimeoutException e = await Assert.ThrowsAsync<DatabaseTimeoutException>(() => run);
                        Assert.True(e.OutcomeUnknown);
                        Assert.False(e.IsTransient);
                    }

                    await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
                        await connection.CreateCommand("SELECT 1").ExecuteAsync(timeout.Token)
                    );
                    break;
            }
        }

        Assert.Equal($"KILL QUERY {ConnectionId}", await killed.Task.WaitAsync(timeout.Token));
    }

    [Fact]
    public async Task Kill_goes_to_the_same_address()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var killed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        int sessions = 0;
        await using MySqlScriptedServer server = await MySqlScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.AcceptLoginAsync(cancellationToken: cancellation);
                if (Interlocked.Increment(ref sessions) > 1)
                {
                    await AnswerKillAsync(session, killed, cancellation);
                    return;
                }

                await session.ReadPacketAsync(cancellation);
                await killed.Task.WaitAsync(cancellation);
                await session.SendErrAsync(1317, "70100", "Query execution was interrupted", cancellation);
                await session.ReadPacketAsync(cancellation);
            }
        );

        // A pool of one is in use by the running command, so a pooled kill connection could never open.
        MySqlSourceOptions options = Options(server.Port);
        options.Server = "db.invalid";
        options.Pooling = true;
        options.MaximumPoolSize = 1;
        options.ForceTextProtocolForTest = true;
        int resolved = 0;
        await using var source = new MySqlSource(options)
        {
            // Only the first connection resolves the name; the kill reuses its remote address.
            Resolver = (_, _) =>
            {
                Interlocked.Increment(ref resolved);
                return Task.FromResult(new[] { IPAddress.Loopback });
            },
        };
        DatabaseConnection connection = await source.OpenConnectionAsync(timeout.Token);
        await using (connection)
        {
            DatabaseCommand command = connection.CreateCommand("SELECT 1 FROM probe_one WHERE SLEEP(10) = 0");
            command.Timeout = TimeSpan.FromMilliseconds(200);
            await Assert.ThrowsAsync<DatabaseTimeoutException>(async () =>
                await command.ExecuteAsync(timeout.Token).AsTask().WaitAsync(timeout.Token)
            );
        }

        Assert.Equal($"KILL QUERY {ConnectionId}", await killed.Task.WaitAsync(timeout.Token));
        Assert.Equal(2, Volatile.Read(ref sessions));
        Assert.Equal(1, Volatile.Read(ref resolved));
    }

    [Fact]
    public async Task Kill_uses_the_same_tls_mode()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var request = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        int sessions = 0;
        await using MySqlScriptedServer server = await MySqlScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                if (Interlocked.Increment(ref sessions) > 1)
                {
                    // This server offers TLS: a Preferred kill connection asks for it (the script cannot finish it).
                    await session.SendHandshakeAsync(cancellationToken: cancellation);
                    request.TrySetResult((await session.ReadPacketAsync(cancellation))!);
                    return;
                }

                // The first offers none, so the Preferred connection falls back to plaintext.
                await session.SendHandshakeAsync(
                    capabilities: MySqlScriptedSession.RequiredCapabilities,
                    cancellationToken: cancellation
                );
                await session.ReadPacketAsync(cancellation);
                await session.SendPacketAsync(new byte[] { 0x01, 0x03 }, cancellation);
                await session.SendOkAsync(cancellationToken: cancellation);
                await session.AnswerSessionSetupAsync(cancellationToken: cancellation);
                await session.ReadPacketAsync(cancellation);
                await session.ReadPacketAsync(cancellation);
            }
        );

        MySqlSourceOptions options = Options(server.Port);
        options.SslMode = MySqlSslMode.Preferred;
        options.CancellationTimeout = TimeSpan.FromSeconds(2);
        await using var source = new MySqlSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(timeout.Token);
        await using (connection)
        {
            DatabaseCommand command = connection.CreateCommand("SELECT 1 FROM probe_one WHERE SLEEP(10) = 0");
            command.Timeout = TimeSpan.FromMilliseconds(200);

            // The kill connection cannot open, so the command's connection is closed.
            DatabaseTimeoutException e = await Assert.ThrowsAsync<DatabaseTimeoutException>(async () =>
                await command.ExecuteAsync(timeout.Token).AsTask().WaitAsync(timeout.Token)
            );
            Assert.True(e.OutcomeUnknown);
            Assert.Contains("KILL QUERY failed", e.Message, StringComparison.Ordinal);
        }

        byte[] head = await request.Task.WaitAsync(timeout.Token);
        Assert.Equal(32, head.Length);
        Assert.Equal(CapabilityFlags.Ssl, BinaryPrimitives.ReadUInt32LittleEndian(head) & CapabilityFlags.Ssl);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_refused_kill_is_named(bool byToken)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        int sessions = 0;
        await using MySqlScriptedServer server = await MySqlScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.AcceptLoginAsync(cancellationToken: cancellation);
                bool kill = Interlocked.Increment(ref sessions) > 1;
                await session.ReadPacketAsync(cancellation);
                if (kill)
                {
                    await session.SendErrAsync(1095, "HY000", "You are not owner of thread 77", cancellation);
                }

                await session.ReadPacketAsync(cancellation);
            }
        );

        var log = new ListLogger();
        MySqlSourceOptions options = Options(server.Port);
        options.CancellationTimeout = TimeSpan.FromSeconds(20);
        options.Logger = log;
        await using var source = new MySqlSource(options);
        await using DatabaseConnection connection = await source.OpenConnectionAsync(timeout.Token);
        DatabaseCommand command = connection.CreateCommand("SELECT 1 FROM probe_one WHERE SLEEP(10) = 0");
        using var cancel = new CancellationTokenSource();
        if (byToken)
        {
            cancel.CancelAfter(TimeSpan.FromMilliseconds(200));
        }
        else
        {
            command.Timeout = TimeSpan.FromMilliseconds(200);
        }

        Exception thrown = await Assert.ThrowsAnyAsync<Exception>(() =>
            command.ExecuteAsync(cancel.Token).AsTask().WaitAsync(timeout.Token)
        );

        Exception? failed = byToken
            ? Assert.IsType<OperationCanceledException>(thrown).InnerException
            : Assert.IsType<DatabaseTimeoutException>(thrown);
        Assert.Contains("KILL QUERY failed", failed!.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Cancellation Timeout", failed.Message, StringComparison.Ordinal);
        Assert.True(Assert.IsAssignableFrom<DatabaseException>(failed).OutcomeUnknown);
        Assert.Equal(1095, Assert.IsType<DatabaseServerException>(failed.InnerException).ErrorNumber);
        Assert.Contains(
            log.Lines,
            line => line.Contains("KILL QUERY", StringComparison.Ordinal) && line.Contains("1095", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task A_connection_dropped_after_the_kill_does_not_blame_the_bound()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var killed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        int sessions = 0;
        await using MySqlScriptedServer server = await MySqlScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.AcceptLoginAsync(cancellationToken: cancellation);
                if (Interlocked.Increment(ref sessions) > 1)
                {
                    await AnswerKillAsync(session, killed, cancellation);
                    return;
                }

                await session.ReadPacketAsync(cancellation);
                await killed.Task.WaitAsync(cancellation);
                await session.CloseAsync();
            }
        );

        MySqlSourceOptions options = Options(server.Port);
        options.CancellationTimeout = TimeSpan.FromSeconds(20);
        await using var source = new MySqlSource(options);
        await using DatabaseConnection connection = await source.OpenConnectionAsync(timeout.Token);
        DatabaseCommand command = connection.CreateCommand("SELECT 1 FROM probe_one WHERE SLEEP(10) = 0");
        command.Timeout = TimeSpan.FromMilliseconds(200);

        DatabaseTimeoutException e = await Assert.ThrowsAsync<DatabaseTimeoutException>(() =>
            command.ExecuteAsync(timeout.Token).AsTask().WaitAsync(timeout.Token)
        );
        Assert.True(e.OutcomeUnknown);
        Assert.Contains("connection was lost", e.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Cancellation Timeout", e.Message, StringComparison.Ordinal);
    }

    // The kill of the expired timeout answers the COMMIT itself: a timeout, not a lost connection.
    [Fact]
    public async Task A_commit_stopped_by_its_timeout_is_a_timeout()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var killed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        int sessions = 0;
        await using MySqlScriptedServer server = await MySqlScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.AcceptLoginAsync(cancellationToken: cancellation);
                if (Interlocked.Increment(ref sessions) > 1)
                {
                    await AnswerKillAsync(session, killed, cancellation);
                    return;
                }

                // SET autocommit=0, START TRANSACTION and the INSERT.
                for (int i = 0; i < 3; i++)
                {
                    await session.ReadPacketAsync(cancellation);
                    await session.SendOkAsync(ServerStatus.InTransaction, cancellationToken: cancellation);
                }

                await session.ReadPacketAsync(cancellation);
                await killed.Task.WaitAsync(cancellation);
                await session.SendErrAsync(1317, "70100", "Query execution was interrupted", cancellation);
                for (int i = 0; i < 2; i++)
                {
                    await session.ReadPacketAsync(cancellation);
                    await session.SendOkAsync(cancellationToken: cancellation);
                }

                await session.ReadPacketAsync(cancellation);
            }
        );

        MySqlSourceOptions options = Options(server.Port);
        options.CancellationTimeout = TimeSpan.FromSeconds(20);
        await using var source = new MySqlSource(options);
        await using DatabaseConnection connection = await source.OpenConnectionAsync(timeout.Token);
        DatabaseTransaction transaction = await connection.BeginTransactionAsync(
            System.Data.IsolationLevel.Unspecified,
            timeout.Token
        );
        await connection.CreateCommand("INSERT INTO t VALUES (1)").ExecuteAsync(timeout.Token);
        ((MySqlConnection)connection).Options.DefaultCommandTimeout = TimeSpan.FromMilliseconds(200);

        DatabaseTimeoutException e = await Assert.ThrowsAsync<DatabaseTimeoutException>(() =>
            transaction.CommitAsync(timeout.Token).AsTask()
        );
        Assert.Contains("COMMIT", e.Message, StringComparison.Ordinal);
        Assert.True(e.OutcomeUnknown);
        Assert.False(e.IsTransient);
        Assert.True(connection.IsBroken);
    }

    [Fact]
    public async Task Kill_without_an_answer_closes_its_connection()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var killed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        int sessions = 0;
        await using MySqlScriptedServer server = await MySqlScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.AcceptLoginAsync(cancellationToken: cancellation);
                if (Interlocked.Increment(ref sessions) > 1)
                {
                    // Takes the kill and never answers it.
                    byte[] packet = (await session.ReadPacketAsync(cancellation))!;
                    killed.TrySetResult(Encoding.UTF8.GetString(packet.AsSpan(1)));
                    await session.ReadPacketAsync(cancellation);
                    return;
                }

                await session.ReadPacketAsync(cancellation);
                await session.ReadPacketAsync(cancellation);
            }
        );

        MySqlSourceOptions options = Options(server.Port);
        // It has to expire, but only after the kill was sent.
        options.CancellationTimeout = TimeSpan.FromSeconds(5);
        await using var source = new MySqlSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(timeout.Token);
        await using (connection)
        {
            DatabaseCommand command = connection.CreateCommand("SELECT 1 FROM probe_one WHERE SLEEP(10) = 0");
            command.Timeout = TimeSpan.FromMilliseconds(200);
            DatabaseTimeoutException e = await Assert.ThrowsAsync<DatabaseTimeoutException>(async () =>
                await command.ExecuteAsync(timeout.Token).AsTask().WaitAsync(timeout.Token)
            );
            Assert.True(e.OutcomeUnknown);
        }

        Assert.Equal($"KILL QUERY {ConnectionId}", await killed.Task.WaitAsync(timeout.Token));

        // The kill connection is closed at its bound; a kill of the kill would open a third session.
        await Task.Delay(TimeSpan.FromSeconds(1), timeout.Token);
        Assert.Equal(2, Volatile.Read(ref sessions));
    }

    // The kill connection: logs in, takes KILL QUERY over COM_QUERY, answers OK and waits for the client to quit.
    private static async Task AnswerKillAsync(
        MySqlScriptedSession session,
        TaskCompletionSource<string> killed,
        CancellationToken cancellation
    )
    {
        byte[] packet = (await session.ReadPacketAsync(cancellation))!;
        Assert.Equal(ComQuery, packet[0]);
        killed.TrySetResult(Encoding.UTF8.GetString(packet.AsSpan(1)));
        await session.SendOkAsync(cancellationToken: cancellation);
        await session.ReadPacketAsync(cancellation);
    }

    // A timer refuses a delay above uint.MaxValue - 1 ms: a longer command timeout means none, as zero does, and a
    // negative one is refused before anything is sent.
    [Fact]
    public async Task Command_timeout_past_the_timer_bound_means_none()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using MySqlScriptedServer server = await MySqlScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.AcceptLoginAsync(cancellationToken: cancellation);
                await session.ReadPacketAsync(cancellation);
                // The answer is late, so the read is armed rather than completed at once.
                await Task.Delay(200, cancellation);
                await session.SendTextResultSetAsync(
                    ["1"],
                    [
                        ["1"],
                    ],
                    cancellationToken: cancellation
                );
                await session.ReadPacketAsync(cancellation);
                await session.SendTextResultSetAsync(
                    ["1"],
                    [
                        ["2"],
                    ],
                    cancellationToken: cancellation
                );
                await session.ReadPacketAsync(cancellation);
            }
        );

        await using var source = new MySqlSource(Options(server.Port));
        await using DatabaseConnection connection = await source.OpenConnectionAsync(timeout.Token);
        DatabaseCommand command = connection.CreateCommand("SELECT 1");
        command.Timeout = TimeSpan.MaxValue;
        Assert.Equal(["1"], await ReadAllAsync(command, timeout.Token));

        DatabaseCommand negative = connection.CreateCommand("SELECT 2");
        negative.Timeout = TimeSpan.FromSeconds(-1);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () => await negative.ExecuteAsync(timeout.Token));
        Assert.Equal(["2"], await ReadAllAsync(connection.CreateCommand("SELECT 2"), timeout.Token));
    }

    private static async Task<List<string>> ReadAllAsync(DatabaseCommand command, CancellationToken cancellationToken)
    {
        var values = new List<string>();
        await using RowReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }

    private static MySqlSourceOptions Options(int port) =>
        new()
        {
            Server = "127.0.0.1",
            Port = port,
            UserId = "u",
            Password = "p",
            SslMode = MySqlSslMode.None,
            Pooling = false,
            DefaultCommandTimeout = TimeSpan.Zero,
            ForceTextProtocolForTest = true,
        };

    private sealed class ListLogger : ISimpleLogger
    {
        private readonly ConcurrentQueue<string> _lines = new();

        public string CategoryName => "test";

        public IReadOnlyList<string> Lines => [.. _lines];

        public bool IsEnabled(LogLevel level) => true;

        public void Log(LogLevel level, string message, Exception? exception = null) => _lines.Enqueue(message);

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) => _lines.Enqueue(message);

        public void Log(LogEvent logEvent) => _lines.Enqueue(logEvent.RenderedMessage);
    }
}
