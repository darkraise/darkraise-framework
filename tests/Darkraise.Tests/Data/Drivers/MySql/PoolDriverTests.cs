using System.Collections.Concurrent;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;
using Darkraise.Data.Drivers.MySql.Protocol;
using Darkraise.Logging;
using Xunit;

namespace Darkraise.Tests.Data.Drivers.MySql;

public sealed class PoolDriverTests
{
    private const byte ComQuery = 0x03;

    // A18's last clause: a connection the server ended while it sat idle (4031) is evicted at rent with its reason
    // logged, and the rent opens a new one without an exception reaching the caller.
    [Fact]
    public async Task Idle_connection_eviction()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var returned = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int sessions = 0;
        await using MySqlScriptedServer server = await MySqlScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                int index = Interlocked.Increment(ref sessions);
                await session.AcceptLoginAsync(cancellationToken: cancellation);
                if (index == 1)
                {
                    await returned.Task.WaitAsync(cancellation);
                    await session.SendErrAsync(
                        4031,
                        "HY000",
                        "The client was disconnected by the server because of inactivity.",
                        cancellation
                    );
                }

                await session.ReadPacketAsync(cancellation);
            }
        );
        var log = new RecordingLogger();
        await using var source = new MySqlSource(Options(server.Port, log));

        MySqlConnection first;
        await using (DatabaseConnection lease = await source.OpenConnectionAsync(timeout.Token))
        {
            first = Assert.IsType<MySqlLease>(lease).Connection;
        }

        Assert.Equal(1, source.Pool!.Idle);
        returned.SetResult();
        await WaitUntilAsync(() => first.Unusable(out _), timeout.Token);

        await using (DatabaseConnection lease = await source.OpenConnectionAsync(timeout.Token))
        {
            Assert.NotSame(first, Assert.IsType<MySqlLease>(lease).Connection);
        }

        Assert.Equal(2, Volatile.Read(ref sessions));
        Assert.Contains(
            log.Lines,
            line =>
                line.StartsWith($"Evicted a pooled connection to 127.0.0.1:{server.Port}/d:", StringComparison.Ordinal)
                && line.Contains("while it was idle", StringComparison.Ordinal)
        );
        Assert.Equal(1, source.Pool.Open);
    }

    // The idle rule's return-time rollback: a connection returned inside a transaction gets ROLLBACK and
    // SET autocommit=1 in one write at return, and stays pooled; a ROLLBACK the server refuses (an XA branch left open,
    // XAER_RMFAIL 1399) closes it.
    [Fact]
    public async Task Return_rolls_back_and_xa_closes()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var queries = new ConcurrentQueue<string>();
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using MySqlScriptedServer server = await MySqlScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.AcceptLoginAsync(cancellationToken: cancellation);
                // The transaction's prefix and its INSERT, each a COM_QUERY of one write.
                await AnswerAsync(session, queries, ServerStatus.Autocommit, cancellation);
                await AnswerAsync(session, queries, ServerStatus.InTransaction, cancellation);
                await AnswerAsync(session, queries, ServerStatus.InTransaction, cancellation);
                // The return: ROLLBACK, SET autocommit=1.
                await AnswerAsync(session, queries, ServerStatus.Autocommit, cancellation);
                await AnswerAsync(session, queries, ServerStatus.Autocommit, cancellation);
                // The second rent: XA START, then the return's ROLLBACK refused and SET autocommit=1.
                await AnswerAsync(session, queries, ServerStatus.Autocommit | ServerStatus.InTransaction, cancellation);
                queries.Enqueue(Query(await session.ReadPacketAsync(cancellation)));
                await session.SendErrAsync(
                    1399,
                    "XAE07",
                    "XAER_RMFAIL: The command cannot be executed when global transaction is in the  ACTIVE state",
                    cancellation
                );
                await AnswerAsync(session, queries, ServerStatus.Autocommit | ServerStatus.InTransaction, cancellation);
                Assert.Null(await session.ReadPacketAsync(cancellation));
                closed.SetResult();
            }
        );
        var writes = new ConcurrentQueue<byte[]>();
        MySqlSourceOptions options = Options(server.Port, new RecordingLogger());
        options.MaximumPoolSize = 1;
        options.ForceTextProtocolForTest = true;
        // The second rent's reset is ResetTests' subject; here XA START is the rent's only write.
        options.ConnectionReset = false;
        options.WriteObserver = bytes => writes.Enqueue(bytes.ToArray());
        await using var source = new MySqlSource(options);

        MySqlConnection held;
        await using (DatabaseConnection lease = await source.OpenConnectionAsync(timeout.Token))
        {
            held = Assert.IsType<MySqlLease>(lease).Connection;
            await lease.BeginTransactionAsync(System.Data.IsolationLevel.Unspecified, timeout.Token);
            Assert.Equal(0, await lease.CreateCommand("INSERT INTO a VALUES (1)").ExecuteAsync(timeout.Token));
            writes.Clear();
        }

        Assert.Equal(["ROLLBACK", "SET autocommit=1"], Queries(Assert.Single(writes)));
        Assert.False(held.InTransaction);
        Assert.False(held.IsBroken);
        Assert.Equal(1, source.Pool!.Idle);

        await using (DatabaseConnection lease = await source.OpenConnectionAsync(timeout.Token))
        {
            Assert.Same(held, Assert.IsType<MySqlLease>(lease).Connection);
            await lease.CreateCommand("XA START 'x'").ExecuteAsync(timeout.Token);
        }

        Assert.True(held.IsBroken);
        await closed.Task.WaitAsync(timeout.Token);
        await WaitUntilAsync(() => source.Pool.Open == 0, timeout.Token);
        Assert.Equal(
            [
                "SET autocommit=0",
                "START TRANSACTION",
                "INSERT INTO a VALUES (1)",
                "ROLLBACK",
                "SET autocommit=1",
                "XA START 'x'",
                "ROLLBACK",
                "SET autocommit=1",
            ],
            queries
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Command_of_an_earlier_rent_is_refused(bool batch)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using MySqlScriptedServer server = await MySqlScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.AcceptLoginAsync(cancellationToken: cancellation);
                while (await session.ReadPacketAsync(cancellation) is not null)
                {
                    await session.SendOkAsync(ServerStatus.Autocommit, cancellationToken: cancellation);
                }
            }
        );
        var writes = new ConcurrentQueue<byte[]>();
        MySqlSourceOptions options = Options(server.Port, new RecordingLogger());
        options.MaximumPoolSize = 1;
        options.ForceTextProtocolForTest = true;
        options.WriteObserver = bytes => writes.Enqueue(bytes.ToArray());
        await using var source = new MySqlSource(options);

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
        await second.CreateCommand("DO 1").ExecuteAsync(timeout.Token);
        Assert.Single(server.Sessions);
    }

    private static Func<Task>[] Executions(DatabaseConnection connection, bool batch, CancellationToken cancellationToken)
    {
        if (batch)
        {
            DatabaseBatch statements = connection.CreateBatch();
            statements.Add("DO 1");
            return
            [
                () => statements.ExecuteAsync(cancellationToken).AsTask(),
                () => statements.ExecuteReaderAsync(cancellationToken).AsTask(),
            ];
        }

        DatabaseCommand command = connection.CreateCommand("DO 1");
        return
        [
            () => command.ExecuteAsync(cancellationToken).AsTask(),
            () => command.ExecuteReaderAsync(cancellationToken).AsTask(),
        ];
    }

    // C-11: the reset counter is an instrument of the pool's own meter.
    private static async Task AnswerAsync(
        MySqlScriptedSession session,
        ConcurrentQueue<string> queries,
        ushort status,
        CancellationToken cancellationToken
    )
    {
        queries.Enqueue(Query(await session.ReadPacketAsync(cancellationToken)));
        await session.SendOkAsync(status, cancellationToken: cancellationToken);
    }

    private static string Query(byte[]? packet)
    {
        Assert.NotNull(packet);
        Assert.Equal(ComQuery, packet[0]);
        return Encoding.UTF8.GetString(packet.AsSpan(1));
    }

    // The COM_QUERY texts of one write, each a packet of its own.
    private static List<string> Queries(byte[] write)
    {
        var texts = new List<string>();
        for (int position = 0; position < write.Length; )
        {
            int length = write[position] | (write[position + 1] << 8) | (write[position + 2] << 16);
            texts.Add(Query(write[(position + 4)..(position + 4 + length)]));
            position += 4 + length;
        }

        return texts;
    }

    private static async Task WaitUntilAsync(Func<bool> condition, CancellationToken cancellationToken)
    {
        while (!condition())
        {
            await Task.Delay(10, cancellationToken);
        }
    }

    private static MySqlSourceOptions Options(int port, ISimpleLogger? log) =>
        new()
        {
            Server = "127.0.0.1",
            Port = port,
            Database = "d",
            UserId = "u",
            Password = "p",
            SslMode = MySqlSslMode.None,
            AllowPublicKeyRetrieval = true,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            Logger = log,
        };

    private sealed class RecordingLogger : ISimpleLogger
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
