using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Data;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;

namespace Darkraise.Tests.Data.Drivers.Postgres;

public sealed class TransactionTests
{
    private const int Int4 = 23;
    private const int TextOid = 25;
    private const int CancelCode = 80877102;

    private const string Refusal =
        "The transaction is not open on the server: its BEGIN failed or a statement ended it. Call RollbackAsync before running another command.";

    [Fact]
    public async Task Begin_is_pipelined_with_the_first_command()
    {
        var stream = new ScriptedStream(
            Backend.Join(Begun(), Selected('T'), Tag("COMMIT"), Ready('I'), Begun(), Selected('T'), Tag("ROLLBACK"), Ready('I'))
        );
        var writes = new List<byte[]>();
        await using PostgresConnection connection = PostgresConnection.ForStream(stream, Options(writes));

        DatabaseTransaction committed = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        Assert.Empty(writes);
        Assert.Equal(7, await ValueAsync(connection));
        List<(char Type, byte[] Body)> sent = Messages(Assert.Single(writes));
        Assert.Equal("PBEPBDES", string.Concat(sent.Select(m => m.Type)));
        Assert.Equal("BEGIN ISOLATION LEVEL READ COMMITTED", ParseText(sent[0].Body));
        await committed.CommitAsync();
        Assert.Equal("COMMIT", QueryText(writes[1]));
        await Assert.ThrowsAsync<InvalidOperationException>(() => committed.CommitAsync().AsTask());

        DatabaseTransaction disposed = await connection.BeginTransactionAsync(IsolationLevel.Unspecified);
        await using (disposed)
        {
            Assert.Equal(2, writes.Count);
            Assert.Equal(7, await ValueAsync(connection));
            Assert.Equal("BEGIN", ParseText(Messages(writes[2])[0].Body));
        }

        Assert.Equal("ROLLBACK", QueryText(writes[3]));
        Assert.Equal(4, writes.Count);

        DatabaseTransaction unused = await connection.BeginTransactionAsync(IsolationLevel.Serializable);
        await unused.CommitAsync();
        Assert.Equal(4, writes.Count);
    }

    [Fact]
    public async Task A_begin_error_surfaces_on_the_first_command()
    {
        // SELECT a runs twice and is prepared (Auto Prepare Min Usages 2); the transaction's first SELECT b is b's second
        // run, so it is prepared too and evicts a (Max Auto Prepare 1): a's Close leads the pipeline.
        var stream = new ScriptedStream(
            Backend.Join(Selected('I'), Preparing('I'), Selected('I'), Backend.Message('3'), Error("25001"), Ready('I'))
        );
        var writes = new List<byte[]>();
        PostgresSourceOptions options = Options(writes);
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
        Assert.False(failure.OutcomeUnknown);
        Assert.Null(failure.StatementIndex);
        List<(char Type, byte[] Body)> sent = Messages(Assert.Single(writes));
        Assert.Equal("CPBEPDBES", string.Concat(sent.Select(m => m.Type)));
        Assert.Equal("", CString(sent[1].Body, 0));
        Assert.Equal("BEGIN ISOLATION LEVEL REPEATABLE READ", ParseText(sent[1].Body));
        Assert.Equal("SELECT b", ParseText(sent[4].Body));
        Assert.False(connection.IsBroken);
        await transaction.RollbackAsync();
        Assert.Single(writes);

        // In a batch the BEGIN's error belongs to no statement.
        var batchStream = new ScriptedStream(Backend.Join(Error("25001"), Ready('I')));
        await using PostgresConnection batchConnection = PostgresConnection.ForStream(batchStream, Options([]));
        DatabaseTransaction batched = await batchConnection.BeginTransactionAsync(IsolationLevel.RepeatableRead);
        DatabaseBatch batch = batchConnection.CreateBatch();
        batch.Add("SELECT a");
        batch.Add("SELECT b");
        DatabaseServerException batchFailure = await Assert.ThrowsAsync<DatabaseServerException>(() =>
            batch.ExecuteAsync().AsTask()
        );
        Assert.Equal("25001", batchFailure.SqlState);
        Assert.Null(batchFailure.StatementIndex);
        Assert.False(batchConnection.IsBroken);
        await batched.RollbackAsync();
    }

    [Fact]
    public async Task The_send_counts_only_the_statements_ready()
    {
        var stream = new ScriptedStream(
            Backend.Join(
                Begun(),
                Selected('T'),
                Tag("ROLLBACK"),
                Ready('I'),
                Selected('I'),
                Tag("SET"),
                Ready('I'),
                Begun(),
                Selected('T'),
                Tag("ROLLBACK"),
                Ready('I')
            )
        );
        await using PostgresConnection connection = PostgresConnection.ForStream(stream, Options([]));

        DatabaseTransaction alone = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        Assert.Equal(7, await ValueAsync(connection));
        Assert.Equal(1, connection.LastExpectedReadyForTests);
        await alone.RollbackAsync();

        Assert.Equal(7, await ValueAsync(connection));
        Assert.True(await connection.ReturnToIdleAsync());
        DatabaseTransaction afterReset = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        Assert.Equal(7, await ValueAsync(connection));
        Assert.Equal(2, connection.LastExpectedReadyForTests);
        await afterReset.RollbackAsync();
    }

    [Theory]
    [InlineData("begin failed")]
    [InlineData("begin cancelled")]
    [InlineData("a statement ended it")]
    public async Task Commands_are_refused_until_the_failed_transaction_ends(string ending)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        // One release per cancel request: each connection's script waits for its own.
        using var cancels = new SemaphoreSlim(0);
        var followUps = new ConcurrentQueue<string>();
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                ReceivedMessage? startup = await session.ReadStartupAsync(cancellation);
                if (BinaryPrimitives.ReadInt32BigEndian(startup!.Value.Body) == CancelCode)
                {
                    cancels.Release();
                    await session.CloseAsync();
                    return;
                }

                await session.SendAuthenticationOkAsync(cancellation);
                await session.SendAsync((byte)'K', Backend.Join(Backend.Int32(42), [1, 2, 3, 4]), cancellation);
                await session.SendReadyForQueryAsync((byte)'I', cancellation);
                await ReadPipelineAsync(session, cancellation);
                switch (ending)
                {
                    case "begin failed":
                        await session.SendRawAsync(Backend.Join(Error("25001"), Ready('I')), cancellation);
                        break;
                    case "begin cancelled":
                        await cancels.WaitAsync(cancellation);
                        await session.SendRawAsync(Backend.Join(Error("57014"), Ready('I')), cancellation);
                        break;
                    default:
                        await session.SendRawAsync(
                            Backend.Join(
                                Begun(),
                                Backend.Message('1'),
                                Backend.Message('2'),
                                Backend.Message('n'),
                                Tag("COMMIT"),
                                Ready('I')
                            ),
                            cancellation
                        );
                        break;
                }

                // The refused commands sent nothing: the next message is the Parse of the command after the transaction.
                ReceivedMessage next = Assert.NotNull(await session.ReadMessageAsync(cancellation));
                Assert.Equal((byte)'P', next.Type);
                followUps.Enqueue(ParseText(next.Body));
                await ReadPipelineAsync(session, cancellation);
                await session.SendRawAsync(Selected('I'), cancellation);
                await session.ReadMessageAsync(cancellation);
            }
        );

        int written = 0;
        await using var source = new PostgresSource(
            new PostgresSourceOptions
            {
                Host = "127.0.0.1",
                Port = server.Port,
                Username = "user",
                SslMode = PostgresSslMode.Disable,
                MaxAutoPrepare = 0,
                Pooling = false,
                WriteObserver = _ => Interlocked.Increment(ref written),
            }
        );

        foreach (bool commit in new[] { false, true })
        {
            await using var connection = (PostgresConnection)await source.OpenConnectionAsync(timeout.Token);
            DatabaseTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, timeout.Token);
            switch (ending)
            {
                case "begin failed":
                    DatabaseServerException failure = await Assert.ThrowsAsync<DatabaseServerException>(() =>
                        connection.CreateCommand("SELECT a").ExecuteAsync(timeout.Token).AsTask()
                    );
                    Assert.Equal("25001", failure.SqlState);
                    break;
                case "begin cancelled":
                    DatabaseCommand slow = connection.CreateCommand("SELECT pg_sleep(10)");
                    slow.Timeout = TimeSpan.FromSeconds(1);
                    await Assert.ThrowsAsync<DatabaseTimeoutException>(() => slow.ExecuteAsync(timeout.Token).AsTask());
                    break;
                default:
                    await connection.CreateCommand("COMMIT").ExecuteAsync(timeout.Token);
                    break;
            }

            Assert.Equal((byte)'I', connection.TransactionStatus);
            int before = Volatile.Read(ref written);
            InvalidOperationException refused = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                connection.CreateCommand("SELECT a").ExecuteAsync(timeout.Token).AsTask()
            );
            Assert.Equal(Refusal, refused.Message);
            DatabaseBatch batch = connection.CreateBatch();
            batch.Add("SELECT a");
            InvalidOperationException refusedBatch = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                batch.ExecuteAsync(timeout.Token).AsTask()
            );
            Assert.Equal(Refusal, refusedBatch.Message);
            Assert.False(connection.IsBroken);

            if (commit)
            {
                await Assert.ThrowsAsync<DatabaseException>(() => transaction.CommitAsync(timeout.Token).AsTask());
            }
            else
            {
                await transaction.RollbackAsync(timeout.Token);
            }

            Assert.Equal(before, Volatile.Read(ref written));
            Assert.Equal(7, await ValueAsync(connection, "SELECT after"));
        }

        await server.WhenScriptsCompleteAsync().WaitAsync(timeout.Token);
        Assert.Equal(["SELECT after", "SELECT after"], followUps);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_transaction_first_command_completes_through_the_pump(bool resetPending)
    {
        const int rows = 2048;
        byte[] value = Encoding.ASCII.GetBytes(new string('v', 1024 - 11));
        byte[] row = Backend.Message('D', Backend.Int16(1), Backend.Int32(value.Length), value);
        byte[] description = Backend.Join(
            Backend.Message('1'),
            Backend.Message('2'),
            Backend.Message('T', Backend.Int16(1), Backend.Column("v", TextOid, -1))
        );
        byte[] large = Backend.Join(description, Backend.Join([.. Enumerable.Repeat(row, rows)]), Tag($"SELECT {rows}"));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.ReadStartupAsync(cancellation);
                await session.SendAuthenticationOkAsync(cancellation);
                await session.SendReadyForQueryAsync((byte)'I', cancellation);
                if (resetPending)
                {
                    await ReadPipelineAsync(session, cancellation);
                    await session.SendRawAsync(Selected('I'), cancellation);
                }

                // The BEGIN's Execute, then the first statement's: its answer goes out before the rest is read.
                for (int executes = 0; executes < 2; )
                {
                    ReceivedMessage? message = await session.ReadMessageAsync(cancellation);
                    executes += Assert.NotNull(message).Type == (byte)'E' ? 1 : 0;
                }

                await session.SendRawAsync(
                    Backend.Join(resetPending ? Backend.Join(Tag("SET"), Ready('I')) : [], Begun(), large),
                    cancellation
                );
                await ReadPipelineAsync(session, cancellation);
                await session.SendRawAsync(Backend.Join(description, Tag("SELECT 0"), Ready('T')), cancellation);
                Assert.Equal((byte)'Q', (await session.ReadMessageAsync(cancellation))?.Type);
                await session.SendRawAsync(Backend.Join(Tag("ROLLBACK"), Ready('I')), cancellation);
                await session.ReadMessageAsync(cancellation);
            },
            new ScriptedServerOptions { ReceiveBufferSize = 4096, SendBufferSize = 4096 }
        );

        int lastWrite = 0;
        await using var source = new PostgresSource(
            new PostgresSourceOptions
            {
                Host = "127.0.0.1",
                Port = server.Port,
                Username = "user",
                SslMode = PostgresSslMode.Disable,
                MaxAutoPrepare = 0,
                Pooling = false,
                SocketBufferSize = 4096,
                CommandTimeout = TimeSpan.Zero,
                WriteObserver = bytes => lastWrite = bytes.Length,
            }
        );
        await using var connection = (PostgresConnection)await source.OpenConnectionAsync(timeout.Token);
        if (resetPending)
        {
            // What the pool does on a return: the next pipeline carries the state reset.
            Assert.Equal(7, await ValueAsync(connection));
            Assert.True(await connection.ReturnToIdleAsync());
        }

        DatabaseTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, timeout.Token);
        DatabaseBatch batch = connection.CreateBatch();
        batch.Add("SELECT a");
        batch.Add("SELECT $1::text AS v").Add(new string('p', 56 * 1024));
        int read = 0;
        async Task ReadAllAsync()
        {
            await using RowReader reader = await batch.ExecuteReaderAsync(timeout.Token);
            do
            {
                while (await reader.ReadAsync(timeout.Token))
                {
                    read++;
                }
            } while (await reader.NextResultAsync(timeout.Token));
        }

        Task run = ReadAllAsync();
        if (await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(10), timeout.Token)) != run)
        {
            foreach (ScriptedSession session in server.Sessions)
            {
                await session.AbortAsync();
            }

            Assert.Fail("The transaction's first command did not complete within 10 s.");
        }

        await run;
        Assert.Equal(rows, read);
        Assert.InRange(lastWrite, 56 * 1024, 60 * 1024);
        Assert.Equal(1 + (resetPending ? 1 : 0), connection.LastExpectedReadyForTests);
        await transaction.RollbackAsync(timeout.Token);
    }

    [Fact]
    public async Task Unsupported_levels_throw_before_io()
    {
        var stream = new ScriptedStream([]);
        var writes = new List<byte[]>();
        await using PostgresConnection connection = PostgresConnection.ForStream(stream, Options(writes));

        await Assert.ThrowsAsync<NotSupportedException>(() => connection.BeginTransactionAsync(IsolationLevel.Snapshot).AsTask());
        await Assert.ThrowsAsync<NotSupportedException>(() => connection.BeginTransactionAsync(IsolationLevel.Chaos).AsTask());
        Assert.Empty(writes);
    }

    [Fact]
    public async Task Commit_of_a_failed_transaction_throws()
    {
        var stream = new ScriptedStream(Backend.Join(Begun(), Error("42P01"), Ready('E'), Tag("ROLLBACK"), Ready('I')));
        var writes = new List<byte[]>();
        await using PostgresConnection connection = PostgresConnection.ForStream(stream, Options(writes));

        DatabaseTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        await Assert.ThrowsAsync<DatabaseServerException>(() => ValueAsync(connection));
        DatabaseException failure = await Assert.ThrowsAsync<DatabaseException>(() => transaction.CommitAsync().AsTask());
        Assert.Contains("rolled back", failure.Message, StringComparison.Ordinal);
        Assert.Equal("COMMIT", QueryText(writes[1]));
        Assert.Equal((byte)'I', connection.TransactionStatus);
    }

    [Fact]
    public async Task A_malformed_commit_tag_breaks()
    {
        var stream = new ScriptedStream(
            Backend.Join(Begun(), Selected('T'), Backend.Message('C', "COMMIT"u8.ToArray()), Ready('I'), Selected('I'))
        );
        await using PostgresConnection connection = PostgresConnection.ForStream(stream, Options([]));
        DatabaseTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        Assert.Equal(7, await ValueAsync(connection));

        await Assert.ThrowsAsync<DatabaseProtocolException>(() => transaction.CommitAsync().AsTask());

        Assert.True(connection.IsBroken);
    }

    private static async Task<int> ValueAsync(PostgresConnection connection, string sql = "SELECT a")
    {
        await using RowReader reader = await connection.CreateCommand(sql).ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return reader.GetInt32(0);
    }

    private static PostgresSourceOptions Options(List<byte[]> writes) =>
        new()
        {
            Host = "127.0.0.1",
            Username = "user",
            SslMode = PostgresSslMode.Disable,
            MaxAutoPrepare = 0,
            WriteObserver = bytes => writes.Add(bytes.ToArray()),
        };

    private static async Task ReadPipelineAsync(ScriptedSession session, CancellationToken cancellation)
    {
        ReceivedMessage message;
        do
        {
            // The end of the stream mid-pipeline fails here, not at a later read.
            message = Assert.NotNull(await session.ReadMessageAsync(cancellation));
        } while (message.Type != (byte)'S');
    }

    // The text of the simple Query that opens the write.
    private static string QueryText(byte[] write)
    {
        Assert.Equal((byte)'Q', write[0]);
        int end = Array.IndexOf(write, (byte)0, 5);
        Assert.Equal(MessageLength(write, 0), end + 1);
        return Encoding.UTF8.GetString(write, 5, end - 5);
    }

    // The frontend messages of one write, in order.
    private static List<(char Type, byte[] Body)> Messages(byte[] write)
    {
        var messages = new List<(char Type, byte[] Body)>();
        for (int at = 0; at < write.Length; at += MessageLength(write, at))
        {
            messages.Add(((char)write[at], write.AsSpan(at + 5, MessageLength(write, at) - 5).ToArray()));
        }

        return messages;
    }

    // The statement text of a Parse body, after its statement name.
    private static string ParseText(byte[] body) => CString(body, Array.IndexOf(body, (byte)0) + 1);

    private static string CString(byte[] body, int start) =>
        Encoding.UTF8.GetString(body, start, Array.IndexOf(body, (byte)0, start) - start);

    private static int MessageLength(byte[] write, int at) => 1 + BinaryPrimitives.ReadInt32BigEndian(write.AsSpan(at + 1));

    private static byte[] Selected(char status) =>
        Backend.Join(
            Backend.Message('1'),
            Backend.Message('2'),
            Backend.Message('T', Backend.Int16(1), Backend.Column("a", Int4, 4)),
            Backend.Message('D', Backend.Int16(1), Backend.Int32(4), Backend.Int32(7)),
            Tag("SELECT 1"),
            Ready(status)
        );

    private static byte[] Preparing(char status) =>
        Backend.Join(
            Backend.Message('1'),
            Backend.Message('t', Backend.Int16(0)),
            Backend.Message('T', Backend.Int16(1), Backend.Column("a", Int4, 4)),
            Backend.Message('2'),
            Backend.Message('D', Backend.Int16(1), Backend.Int32(4), Backend.Int32(7)),
            Tag("SELECT 1"),
            Ready(status)
        );

    // The extended-protocol BEGIN's answer: ParseComplete, BindComplete, CommandComplete.
    private static byte[] Begun() => Backend.Join(Backend.Message('1'), Backend.Message('2'), Tag("BEGIN"));

    private static byte[] Tag(string tag) => Backend.Message('C', Backend.CString(tag));

    private static byte[] Ready(char status) => Backend.Message('Z', [(byte)status]);

    private static byte[] Error(string code) =>
        Backend.Message('E', Backend.Fields(('S', "ERROR"), ('V', "ERROR"), ('C', code), ('M', "failed")));
}
