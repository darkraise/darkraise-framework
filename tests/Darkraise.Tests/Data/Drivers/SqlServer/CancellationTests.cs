using System.Buffers.Binary;
using System.Data;
using System.Diagnostics;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;
using Darkraise.Data.Drivers.SqlServer.Protocol;
using Xunit;
using static Darkraise.Tests.Data.Drivers.SqlServer.TdsWrites;

namespace Darkraise.Tests.Data.Drivers.SqlServer;

public sealed class CancellationTests
{
    private const ushort More = 0x0001;
    private const ushort DoneError = 0x0002;
    private const ushort Count = 0x0010;
    private const ushort AttentionAck = 0x0020;
    private const ushort InsertCommand = 0xC3;
    private const byte DoneProc = 0xFE;
    private const byte DoneInProc = 0xFF;
    private const byte Open = 0x00;
    private const byte EndOfMessage = 0x01;
    private const long First = 0x0102030405060708;

    private const string Commit = "SET IMPLICIT_TRANSACTIONS OFF; COMMIT TRANSACTION";
    private const string Rollback = "SET IMPLICIT_TRANSACTIONS OFF; IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION";
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(500);

    [Fact]
    public async Task Attention_acknowledged()
    {
        var writes = new List<ReadOnlyMemory<byte>>();
        await RunAsync(
            async (session, cancellation) =>
            {
                for (int i = 0; i < 2; i++)
                {
                    await session.ReadMessageAsync(cancellation);
                    Assert.Equal(PacketType.Attention, (await session.ReadMessageAsync(cancellation)).Type);
                    await session.SendAsync(new TdsTokenBuilder().Done(AttentionAck, 0), cancellation);
                }

                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(SelectOne(), cancellation);
            },
            async connection =>
            {
                DatabaseCommand timed = connection.CreateCommand("WAITFOR DELAY '00:00:10'");
                timed.Timeout = Short;
                DatabaseTimeoutException timeout = await Assert.ThrowsAsync<DatabaseTimeoutException>(() =>
                    timed.ExecuteAsync(Token).AsTask()
                );
                Assert.False(timeout.IsTransient);
                Assert.False(timeout.OutcomeUnknown);

                using var cancel = new CancellationTokenSource(Short);
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                    connection.CreateCommand("WAITFOR DELAY '00:00:10'").ExecuteAsync(cancel.Token).AsTask()
                );

                Assert.False(connection.IsBroken);
                Assert.Equal(1, await ScalarAsync(connection));
            },
            writes
        );
        Assert.Equal(2, Messages(writes).Count(m => m.Type == PacketType.Attention));
    }

    // A timer refuses a delay above uint.MaxValue - 1 milliseconds (about 49.7 days): a longer bound means none.
    [Fact]
    public async Task Timeout_past_the_timer_limit_is_none()
    {
        var writes = new List<ReadOnlyMemory<byte>>();
        await RunAsync(
            async (session, cancellation) =>
            {
                for (int i = 0; i < 2; i++)
                {
                    await session.ReadMessageAsync(cancellation);
                    await session.SendAsync(SelectOne(), cancellation);
                }
            },
            async connection =>
            {
                Assert.Equal(1, await ScalarAsync(connection));
                DatabaseCommand command = connection.CreateCommand("SELECT 1");
                command.Timeout = TimeSpan.FromDays(60);
                RowReader reader = await command.ExecuteReaderAsync(Token);
                await using (reader)
                {
                    Assert.True(await reader.ReadAsync(Token));
                    Assert.Equal(1, reader.GetInt32(0));
                }

                Assert.False(connection.IsBroken);
            },
            writes,
            options => options.CommandTimeout = TimeSpan.FromDays(60)
        );
    }

    [Fact]
    public async Task Cancelled_before_write()
    {
        // A token cancelled before the request is written refuses the command, the batch and the script before any I/O,
        // so an explicit transaction stays usable.
        var writes = new List<ReadOnlyMemory<byte>>();
        await RunAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(BeginAnswer(First), cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(RollbackAnswer(First), cancellation);
            },
            async connection =>
            {
                DatabaseTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.Unspecified, Token);
                using var cancel = new CancellationTokenSource();
                await cancel.CancelAsync();
                writes.Clear();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                    connection.CreateCommand("SELECT 1").ExecuteAsync(cancel.Token).AsTask()
                );
                DatabaseBatch batch = connection.CreateBatch();
                batch.Add("SELECT 1");
                batch.Add("SELECT 2");
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => batch.ExecuteAsync(cancel.Token).AsTask());
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                    connection.ExecuteScriptAsync("SELECT 1", cancel.Token).AsTask()
                );
                Assert.Empty(writes);
                Assert.False(transaction.IsLost);
                await transaction.RollbackAsync(Token);
            },
            writes
        );
    }

    [Fact]
    public async Task No_acknowledgement()
    {
        foreach (bool byToken in new[] { false, true })
        {
            await RunAsync(
                async (session, cancellation) =>
                {
                    await session.ReadMessageAsync(cancellation);
                    Assert.Equal(PacketType.Attention, (await session.ReadMessageAsync(cancellation)).Type);
                    await ReadUntilClosedAsync(session, cancellation);
                },
                async connection =>
                {
                    DatabaseCommand command = connection.CreateCommand("WAITFOR DELAY '00:00:10'");
                    var watch = Stopwatch.StartNew();
                    if (byToken)
                    {
                        using var cancel = new CancellationTokenSource(Short);
                        OperationCanceledException cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                            command.ExecuteAsync(cancel.Token).AsTask()
                        );
                        Assert.True(Assert.IsType<DatabaseConnectionException>(cancelled.InnerException).OutcomeUnknown);
                    }
                    else
                    {
                        command.Timeout = Short;
                        DatabaseTimeoutException timeout = await Assert.ThrowsAsync<DatabaseTimeoutException>(() =>
                            command.ExecuteAsync(Token).AsTask()
                        );
                        Assert.True(timeout.OutcomeUnknown);
                    }

                    // The command and the acknowledgement end after half a second each, but a busy runner is slow to notice;
                    // a client that waits for the server never ends.
                    Assert.True(watch.Elapsed < TimeSpan.FromSeconds(25), $"{watch.Elapsed}");
                    Assert.True(connection.IsBroken);
                },
                [],
                options => options.CancellationTimeout = Short
            );
        }
    }

    [Fact]
    public async Task Finished_statement_before_attention()
    {
        // Outside a transaction the INSERT that finished is committed: a replay would apply it twice.
        await RunAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendPacketAsync(Open, new TdsTokenBuilder().Done(More | Count, 1, InsertCommand), cancellation);
                Assert.Equal(PacketType.Attention, (await session.ReadMessageAsync(cancellation)).Type);
                await session.SendPacketAsync(EndOfMessage, new TdsTokenBuilder().Done(AttentionAck, 0), cancellation);
            },
            async connection =>
            {
                DatabaseCommand command = connection.CreateCommand("INSERT INTO t VALUES (1); WAITFOR DELAY '00:00:10'");
                command.Timeout = Short;
                DatabaseTimeoutException timeout = await Assert.ThrowsAsync<DatabaseTimeoutException>(() =>
                    command.ExecuteAsync(Token).AsTask()
                );
                Assert.True(timeout.OutcomeUnknown);
                Assert.False(connection.IsBroken);
            },
            []
        );

        // Inside the wrap the rollback request undoes it.
        var writes = new List<ReadOnlyMemory<byte>>();
        await RunAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(BeginAnswer(First), cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendPacketAsync(
                    Open,
                    new TdsTokenBuilder().Done(Count, 1, InsertCommand, DoneInProc),
                    cancellation
                );
                Assert.Equal(PacketType.Attention, (await session.ReadMessageAsync(cancellation)).Type);
                await session.SendPacketAsync(EndOfMessage, new TdsTokenBuilder().Done(AttentionAck, 0), cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(RollbackAnswer(First), cancellation);
            },
            async connection =>
            {
                writes.Clear();
                DatabaseBatch batch = connection.CreateBatch();
                batch.Add("INSERT INTO t VALUES (@p0)").Add(1);
                batch.Add("WAITFOR DELAY '00:00:10'");
                DatabaseTimeoutException timeout = await Assert.ThrowsAsync<DatabaseTimeoutException>(() =>
                    batch.ExecuteAsync(Token).AsTask()
                );
                Assert.False(timeout.OutcomeUnknown);
                Assert.False(connection.IsBroken);
            },
            writes,
            options => options.CommandTimeout = Short
        );
        IReadOnlyList<WrittenMessage> messages = Messages(writes);
        Assert.Equal<byte>(
            [PacketType.SqlBatch, PacketType.Rpc, PacketType.Attention, PacketType.SqlBatch],
            messages.Select(m => m.Type)
        );
        Assert.Equal(Rollback, BatchText(messages[3].Payload.Span));
    }

    [Fact]
    public async Task Cancel_during_write()
    {
        // Task 9 pinned the IGNORE answer on both servers: the message ends at the next packet with EOM|IGNORE, the
        // server answers it with DONE(Error) and the ATTENTION behind it with DONE(Attention).
        var writes = new List<ReadOnlyMemory<byte>>();
        using var cancel = new CancellationTokenSource();
        bool armed = false;
        await RunAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                Assert.Equal(PacketType.Attention, (await session.ReadMessageAsync(cancellation)).Type);
                await session.SendAsync(new TdsTokenBuilder().Done(DoneError, 0), cancellation);
                await session.SendAsync(new TdsTokenBuilder().Done(AttentionAck, 0), cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(SelectOne(), cancellation);
            },
            async connection =>
            {
                writes.Clear();
                Volatile.Write(ref armed, true);
                string sql = "SELECT '" + new string('x', 20_000) + "'";
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                    connection.CreateCommand(sql).ExecuteAsync(cancel.Token).AsTask()
                );
                Volatile.Write(ref armed, false);
                Assert.False(connection.IsBroken);
                Assert.Equal(1, await ScalarAsync(connection));
            },
            writes,
            options =>
            {
                Action<ReadOnlyMemory<byte>> record = options.WriteObserver!;
                options.WriteObserver = bytes =>
                {
                    record(bytes);
                    if (Volatile.Read(ref armed) && bytes.Span[0] == PacketType.SqlBatch && bytes.Span[1] == 0)
                    {
                        cancel.Cancel();
                    }
                };
            }
        );
        IReadOnlyList<WrittenMessage> messages = Messages(writes);
        Assert.Equal(PacketStatus.EndOfMessage | PacketStatus.Ignore, messages[0].LastStatus);
        Assert.Equal(0, messages[0].FirstStatus);
        Assert.Equal(PacketType.Attention, messages[1].Type);
        Assert.Equal(2, Packets(writes).TakeWhile(p => p.Type == PacketType.SqlBatch).Count());
    }

    [Fact]
    public async Task Write_bound()
    {
        var release = new TaskCompletionSource();
        await RunAsync(
            async (session, cancellation) =>
            {
                await release.Task.WaitAsync(cancellation);
            },
            async connection =>
            {
                DatabaseCommand command = connection.CreateCommand("SELECT '" + new string('x', 2_000_000) + "'");
                command.Timeout = TimeSpan.FromSeconds(1);
                var watch = Stopwatch.StartNew();
                DatabaseTimeoutException timeout = await Assert.ThrowsAsync<DatabaseTimeoutException>(() =>
                    command.ExecuteAsync(Token).AsTask()
                );
                Assert.True(watch.Elapsed < TimeSpan.FromSeconds(6), $"{watch.Elapsed}");
                Assert.False(timeout.OutcomeUnknown);
                Assert.True(connection.IsBroken);
                release.SetResult();
            },
            [],
            options =>
            {
                options.CancellationTimeout = Short;
                options.SocketBufferSizeForTest = 4096;
            },
            new SqlServerScriptedServerOptions { SocketBufferSize = 4096 }
        );
    }

    [Fact]
    public async Task Broken_socket()
    {
        // After the request was written: the server may have run it.
        await RunAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.CloseAsync();
            },
            async connection =>
            {
                DatabaseConnectionException broken = await Assert.ThrowsAsync<DatabaseConnectionException>(() =>
                    connection.CreateCommand("SELECT 1").ExecuteAsync(Token).AsTask()
                );
                Assert.True(broken.OutcomeUnknown);
                Assert.False(broken.IsTransient);
            },
            []
        );

        // Before the request's last packet left: the server ran nothing.
        var closed = new TaskCompletionSource();
        await RunAsync(
            async (session, cancellation) =>
            {
                await session.CloseAsync();
                closed.SetResult();
            },
            async connection =>
            {
                await closed.Task.WaitAsync(Token);
                DatabaseConnectionException broken = await Assert.ThrowsAsync<DatabaseConnectionException>(() =>
                    connection.CreateCommand("SELECT '" + new string('x', 2_000_000) + "'").ExecuteAsync(Token).AsTask()
                );
                Assert.False(broken.OutcomeUnknown);
                Assert.True(broken.IsTransient);
            },
            []
        );
    }

    [Fact]
    public async Task Interrupted_transaction()
    {
        await RunAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(BeginAnswer(First), cancellation);
                await session.ReadMessageAsync(cancellation);
                Assert.Equal(PacketType.Attention, (await session.ReadMessageAsync(cancellation)).Type);
                await session.SendAsync(new TdsTokenBuilder().Done(AttentionAck, 0), cancellation);
                Assert.Equal(Rollback, BatchText((await session.ReadMessageAsync(cancellation)).Payload.Span));
                await session.SendAsync(RollbackAnswer(First), cancellation);
            },
            async connection =>
            {
                DatabaseTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.Unspecified, Token);
                DatabaseCommand command = connection.CreateCommand("WAITFOR DELAY '00:00:10'");
                command.Timeout = Short;
                await Assert.ThrowsAsync<DatabaseTimeoutException>(() => command.ExecuteAsync(Token).AsTask());
                Assert.True(transaction.IsLost);
                await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    connection.CreateCommand("SELECT 1").ExecuteAsync(Token).AsTask()
                );
                DatabaseException commit = await Assert.ThrowsAsync<DatabaseException>(() =>
                    transaction.CommitAsync(Token).AsTask()
                );
                Assert.Contains("timeout or cancellation interrupted", commit.Message, StringComparison.Ordinal);
                await transaction.RollbackAsync(Token);
                Assert.False(connection.IsBroken);
            },
            []
        );
    }

    [Fact]
    public async Task Interrupted_end_and_begin()
    {
        // A commit request stopped after its SET, before its COMMIT: one rollback request, and the connection stays
        // usable once it ends the transaction, or breaks when the descriptor stays set.
        foreach (bool rollbackEnds in new[] { true, false })
        {
            var writes = new List<ReadOnlyMemory<byte>>();
            await RunAsync(
                async (session, cancellation) =>
                {
                    await session.ReadMessageAsync(cancellation);
                    await session.SendAsync(BeginAnswer(First), cancellation);
                    await InterruptAsync(session, new TdsTokenBuilder().Done(More, 0), cancellation);
                    Assert.Equal(Rollback, BatchText((await session.ReadMessageAsync(cancellation)).Payload.Span));
                    await session.SendAsync(
                        rollbackEnds ? RollbackAnswer(First) : new TdsTokenBuilder().Done(More, 0).Done(0, 0),
                        cancellation
                    );
                },
                async connection =>
                {
                    DatabaseTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.Unspecified, Token);
                    DatabaseTimeoutException timeout = await Assert.ThrowsAsync<DatabaseTimeoutException>(() =>
                        transaction.CommitAsync(Token).AsTask()
                    );
                    Assert.False(timeout.OutcomeUnknown);
                    Assert.Equal(!rollbackEnds, connection.IsBroken);
                },
                writes,
                options => options.CommandTimeout = Short
            );
            Assert.Single(Messages(writes), m => m.Type == PacketType.Attention);
        }

        // A rollback request stopped before its ROLLBACK: one more rollback request.
        await RunAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(BeginAnswer(First), cancellation);
                await InterruptAsync(session, new TdsTokenBuilder().Done(More, 0), cancellation);
                Assert.Equal(Rollback, BatchText((await session.ReadMessageAsync(cancellation)).Payload.Span));
                await session.SendAsync(RollbackAnswer(First), cancellation);
            },
            async connection =>
            {
                DatabaseTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.Unspecified, Token);
                await Assert.ThrowsAsync<DatabaseTimeoutException>(() => transaction.RollbackAsync(Token).AsTask());
                Assert.False(connection.IsBroken);
            },
            [],
            options => options.CommandTimeout = Short
        );

        // A begin request stopped after its BEGIN TRANSACTION, before implicit transactions went on.
        await RunAsync(
            async (session, cancellation) =>
            {
                await InterruptAsync(
                    session,
                    new TdsTokenBuilder().EnvChange(EnvChangeType.BeginTransaction, Bytes(First), []).Done(More, 0),
                    cancellation
                );
                Assert.Equal(Rollback, BatchText((await session.ReadMessageAsync(cancellation)).Payload.Span));
                await session.SendAsync(RollbackAnswer(First), cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(SelectOne(), cancellation);
            },
            async connection =>
            {
                await Assert.ThrowsAsync<DatabaseTimeoutException>(() =>
                    connection.BeginTransactionAsync(IsolationLevel.Unspecified, Token).AsTask()
                );
                Assert.False(connection.IsBroken);
                Assert.Equal(1, await ScalarAsync(connection));
            },
            [],
            options => options.CommandTimeout = Short
        );

        // A commit whose response carries the commit ENVCHANGE while the timeout fires: committed.
        var committed = new List<ReadOnlyMemory<byte>>();
        await RunAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(BeginAnswer(First), cancellation);
                await InterruptAsync(
                    session,
                    new TdsTokenBuilder().Done(More, 0).EnvChange(EnvChangeType.CommitTransaction, [], Bytes(First)),
                    cancellation
                );
            },
            async connection =>
            {
                committed.Clear();
                DatabaseTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.Unspecified, Token);
                await transaction.CommitAsync(Token);
                Assert.False(connection.IsBroken);
            },
            committed,
            options => options.CommandTimeout = Short
        );
        Assert.Equal<byte>(
            [PacketType.SqlBatch, PacketType.SqlBatch, PacketType.Attention],
            Messages(committed).Select(m => m.Type)
        );
    }

    [Fact]
    public async Task Wrap_commit_interrupted()
    {
        // A wrapped batch whose commit request is cancelled before any answer: the attention, then one rollback
        // request, and the connection stays usable.
        var writes = new List<ReadOnlyMemory<byte>>();
        var commitRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await RunAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(BeginAnswer(First), cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(
                    new TdsTokenBuilder()
                        .Done(Count, 1, InsertCommand, DoneInProc)
                        .ReturnStatus(0)
                        .Done(More, 0, kind: DoneProc)
                        .Done(Count, 1, InsertCommand, DoneInProc)
                        .ReturnStatus(0)
                        .Done(0, 0, kind: DoneProc),
                    cancellation
                );
                Assert.Equal(Commit, BatchText((await session.ReadMessageAsync(cancellation)).Payload.Span));
                commitRead.SetResult();
                Assert.Equal(PacketType.Attention, (await session.ReadMessageAsync(cancellation)).Type);
                await session.SendAsync(new TdsTokenBuilder().Done(AttentionAck, 0), cancellation);
                Assert.Equal(Rollback, BatchText((await session.ReadMessageAsync(cancellation)).Payload.Span));
                await session.SendAsync(RollbackAnswer(First), cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(SelectOne(), cancellation);
            },
            async connection =>
            {
                writes.Clear();
                DatabaseBatch batch = connection.CreateBatch();
                batch.Add("INSERT INTO t VALUES (@p0)").Add(1);
                batch.Add("INSERT INTO t VALUES (@p0)").Add(2);
                using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
                Task<long> run = batch.ExecuteAsync(cancel.Token).AsTask();
                await commitRead.Task.WaitAsync(Token);
                await cancel.CancelAsync();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
                Assert.False(connection.IsBroken);
                Assert.Equal(1, await ScalarAsync(connection));
            },
            writes
        );

        IReadOnlyList<WrittenMessage> messages = Messages(writes);
        Assert.Equal<byte>(
            [PacketType.SqlBatch, PacketType.Rpc, PacketType.SqlBatch, PacketType.Attention, PacketType.SqlBatch],
            messages.Take(5).Select(m => m.Type)
        );
        Assert.Equal([Commit, Rollback], new[] { messages[2], messages[4] }.Select(m => BatchText(m.Payload.Span)));
        Assert.Single(messages, m => m.Type == PacketType.SqlBatch && BatchText(m.Payload.Span) == Rollback);
    }

    // Reads a request, answers its first part in a packet that leaves the message open, waits for the attention and
    // ends the message with DONE(Attention).
    private static async Task InterruptAsync(
        SqlServerScriptedSession session,
        TdsTokenBuilder partial,
        CancellationToken cancellation
    )
    {
        await session.ReadMessageAsync(cancellation);
        await session.SendPacketAsync(Open, partial, cancellation);
        Assert.Equal(PacketType.Attention, (await session.ReadMessageAsync(cancellation)).Type);
        await session.SendPacketAsync(EndOfMessage, new TdsTokenBuilder().Done(AttentionAck, 0), cancellation);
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

    private static async Task<int> ScalarAsync(DatabaseConnection connection)
    {
        RowReader reader = await connection.CreateCommand("SELECT 1").ExecuteReaderAsync(Token);
        await using (reader)
        {
            Assert.True(await reader.ReadAsync(Token));
            return reader.GetInt32(0);
        }
    }

    private static TdsTokenBuilder SelectOne() =>
        new TdsTokenBuilder().ColMetadata(new ColumnSpec("a", TdsTokenBuilder.Types.IntN, 4)).Row(1).Done(Count, 1, 0xC1);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static TdsTokenBuilder BeginAnswer(long descriptor) =>
        new TdsTokenBuilder().EnvChange(EnvChangeType.BeginTransaction, Bytes(descriptor), []).Done(More, 0).Done(0, 0);

    private static TdsTokenBuilder RollbackAnswer(long descriptor) =>
        new TdsTokenBuilder().Done(More, 0).EnvChange(EnvChangeType.RollbackTransaction, [], Bytes(descriptor)).Done(0, 0);

    private static byte[] Bytes(long descriptor)
    {
        byte[] bytes = new byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(bytes, descriptor);
        return bytes;
    }

    private static string BatchText(ReadOnlySpan<byte> payload) => Encoding.Unicode.GetString(payload[22..]);

    private static async Task RunAsync(
        Func<SqlServerScriptedSession, CancellationToken, Task> afterLogin,
        Func<DatabaseConnection, Task> client,
        List<ReadOnlyMemory<byte>> writes,
        Action<SqlServerSourceOptions>? configure = null,
        SqlServerScriptedServerOptions? serverOptions = null
    )
    {
        await using SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.AcceptLoginAsync(cancellationToken: cancellation);
                await afterLogin(session, cancellation);
            },
            serverOptions
        );
        SqlServerSourceOptions options = new()
        {
            DataSource = $"127.0.0.1,{server.Port}",
            UserId = "user",
            Password = "password",
            InitialCatalog = "darkraise",
            RootCertificate = SqlServerScriptedServer.RootPath,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            // A busy runner can delay the scripted acknowledgement past the 2 s default and break the connection; the
            // tests of the bound itself set Short.
            CancellationTimeout = TimeSpan.FromSeconds(30),
            Pooling = false,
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
            DatabaseConnection connection = await source.OpenConnectionAsync(Token);
            await using (connection)
            {
                await client(connection);
            }
        }

        await server.WhenScriptsCompleteAsync();
    }
}
