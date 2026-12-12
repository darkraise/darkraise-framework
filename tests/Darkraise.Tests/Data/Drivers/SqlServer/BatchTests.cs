using System.Buffers.Binary;
using System.Data;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;
using Darkraise.Data.Drivers.SqlServer.Protocol;
using Xunit;
using static Darkraise.Tests.Data.Drivers.SqlServer.TdsWrites;

namespace Darkraise.Tests.Data.Drivers.SqlServer;

public sealed class BatchTests
{
    private const ushort More = 0x0001;
    private const ushort DoneError = 0x0002;
    private const ushort Count = 0x0010;
    private const ushort InsertCommand = 0xC3;
    private const byte DoneProc = 0xFE;
    private const byte DoneInProc = 0xFF;
    private const long First = 0x0102030405060708;

    private const string Begin = "BEGIN TRANSACTION; SET IMPLICIT_TRANSACTIONS ON";
    private const string Commit = "SET IMPLICIT_TRANSACTIONS OFF; COMMIT TRANSACTION";
    private const string Rollback = "SET IMPLICIT_TRANSACTIONS OFF; IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION";

    // A call's procedure header (0xFFFF, sp_executesql) behind the TDS 7.2+ batch flag, and behind the older ones.
    private static readonly byte[] Separated = [0xFF, 0xFF, 0xFF, 0x0A, 0x00, 0x00, 0x00];
    private static readonly byte[] SeparatedOld = [0x80, 0xFF, 0xFF, 0x0A, 0x00, 0x00, 0x00];
    private static readonly byte[] SeparatedNoExecute = [0xFE, 0xFF, 0xFF, 0x0A, 0x00, 0x00, 0x00];

    [Fact]
    public async Task Request_counts()
    {
        // Outside a transaction: the begin request, the batch, the commit request.
        var writes = new List<ReadOnlyMemory<byte>>();
        await RunAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(BeginAnswer(First), cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(InsertCalls(3), cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(CommitAnswer(First), cancellation);
            },
            async connection =>
            {
                writes.Clear();
                Assert.Equal(3, await InsertBatch(connection, 3).ExecuteAsync(Token));
                Assert.False(connection.IsBroken);
            },
            writes
        );
        IReadOnlyList<WrittenMessage> messages = Messages(writes);
        Assert.Equal<byte>([PacketType.SqlBatch, PacketType.Rpc, PacketType.SqlBatch], messages.Select(m => m.Type));
        Assert.Equal([Begin, Commit], new[] { messages[0], messages[2] }.Select(m => BatchText(m.Payload.Span)));
        Assert.Equal([0, First, First], messages.Select(m => Descriptor(m.Payload.Span)));
        AssertCalls(messages[1].Payload.Span, 3);

        // Inside an explicit transaction: the batch alone.
        writes = [];
        await RunAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(BeginAnswer(First), cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(InsertCalls(3), cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(CommitAnswer(First), cancellation);
            },
            async connection =>
            {
                DatabaseTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.Unspecified, Token);
                writes.Clear();
                Assert.Equal(3, await InsertBatch(connection, 3).ExecuteAsync(Token));
                IReadOnlyList<WrittenMessage> batch = Messages(writes);
                WrittenMessage rpc = Assert.Single(batch);
                Assert.Equal(PacketType.Rpc, rpc.Type);
                Assert.Equal(First, Descriptor(rpc.Payload.Span));
                AssertCalls(rpc.Payload.Span, 3);
                await transaction.CommitAsync(Token);
            },
            writes
        );

        // One statement outside a transaction: one message, no wrap.
        writes = [];
        await RunAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(InsertCalls(1), cancellation);
            },
            async connection =>
            {
                writes.Clear();
                Assert.Equal(1, await InsertBatch(connection, 1).ExecuteAsync(Token));
            },
            writes
        );
        WrittenMessage single = Assert.Single(Messages(writes));
        Assert.Equal(PacketType.Rpc, single.Type);
        AssertCalls(single.Payload.Span, 1);
    }

    [Fact]
    public async Task Wrap_lost_states()
    {
        // A deadlock in the second of three calls: the server rolls back and the third call never runs.
        await AssertRolledBackAsync(
            new TdsTokenBuilder()
                .Done(Count, 1, InsertCommand, DoneInProc)
                .ReturnStatus(0)
                .Done(More, 0, kind: DoneProc)
                .Error(1205, 51, 13, "deadlocked")
                .EnvChange(EnvChangeType.RollbackTransaction, [], Bytes(First))
                .Done(DoneError, 0, kind: DoneProc),
            number: 1205,
            index: 1
        );

        // A batch-aborting duplicate key in the first call: one DONEPROC for three calls.
        await AssertRolledBackAsync(
            new TdsTokenBuilder()
                .Error(2627, 1, 14, "duplicate")
                .EnvChange(EnvChangeType.RollbackTransaction, [], Bytes(First))
                .Done(DoneError, 0, kind: DoneProc),
            number: 2627,
            index: 0
        );

        List<ReadOnlyMemory<byte>> writes;

        // A caller's COMMIT in the second call, or the server ending the transaction there: part of the batch may stand.
        foreach (
            (byte type, string fault) in new[]
            {
                (EnvChangeType.CommitTransaction, "statement 1 committed the driver's transaction"),
                (EnvChangeType.TransactionEnded, "ended the driver's transaction at the batch's statement 1"),
            }
        )
        {
            writes = new List<ReadOnlyMemory<byte>>();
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
                            .EnvChange(type, [], Bytes(First))
                            .Done(0, 0, kind: DoneInProc)
                            .Error(266, 2, 16, "mismatching BEGIN and COMMIT")
                            .ReturnStatus(0)
                            .Done(More, 0, kind: DoneProc)
                            .Done(Count, 1, InsertCommand, DoneInProc)
                            .ReturnStatus(0)
                            .Done(0, 0, kind: DoneProc),
                        cancellation
                    );
                    await session.ReadMessageAsync(cancellation);
                    await session.SendAsync(RollbackAnswer(), cancellation);
                },
                async connection =>
                {
                    writes.Clear();
                    DatabaseException failed = await Assert.ThrowsAsync<DatabaseException>(() =>
                        InsertBatch(connection, 3).ExecuteAsync(Token).AsTask()
                    );
                    Assert.Contains(fault, failed.Message, StringComparison.Ordinal);
                    Assert.True(failed.OutcomeUnknown);
                    Assert.False(failed.IsTransient);
                    Assert.False(connection.IsBroken);
                },
                writes
            );
            Assert.Equal(PacketType.Rpc, Messages(writes)[1].Type);
            Assert.Equal(Rollback, BatchText(Messages(writes)[2].Payload.Span));
        }

        // A caller's raw BEGIN TRANSACTION is open: no wrap, one message carrying its descriptor.
        writes = [];
        await RunAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(
                    new TdsTokenBuilder().EnvChange(EnvChangeType.BeginTransaction, Bytes(First), []).Done(0, 0),
                    cancellation
                );
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(InsertCalls(2), cancellation);
            },
            async connection =>
            {
                await connection.CreateCommand("BEGIN TRANSACTION").ExecuteAsync(Token);
                writes.Clear();
                Assert.Equal(2, await InsertBatch(connection, 2).ExecuteAsync(Token));
            },
            writes
        );
        WrittenMessage raw = Assert.Single(Messages(writes));
        Assert.Equal(PacketType.Rpc, raw.Type);
        Assert.Equal(First, Descriptor(raw.Payload.Span));
    }

    [Fact]
    public async Task Reader_wrap_failure()
    {
        foreach (bool readEveryRow in new[] { false, true })
        {
            var writes = new List<ReadOnlyMemory<byte>>();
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
                            .ColMetadata(new ColumnSpec("a", TdsTokenBuilder.Types.IntN, 4))
                            .Row(7)
                            .Done(Count, 1, 0xC1, DoneInProc)
                            .ReturnStatus(0)
                            .Done(0, 0, kind: DoneProc),
                        cancellation
                    );
                    await session.ReadMessageAsync(cancellation);
                    await session.SendAsync(
                        new TdsTokenBuilder().Done(More, 0).Error(50000, 1, 16, "refused").Done(DoneError, 0),
                        cancellation
                    );
                    await session.ReadMessageAsync(cancellation);
                    await session.SendAsync(RollbackAnswer(First), cancellation);
                },
                async connection =>
                {
                    writes.Clear();
                    DatabaseBatch batch = connection.CreateBatch();
                    batch.Add("INSERT INTO t VALUES (@p0)").Add(1);
                    batch.Add("SELECT a FROM t WHERE a = @p0").Add(7);
                    RowReader reader = await batch.ExecuteReaderAsync(Token);
                    Assert.Equal(0, reader.FieldCount);
                    Assert.Equal(1, reader.RecordsAffected);
                    Assert.False(await reader.ReadAsync(Token));
                    Assert.True(await reader.NextResultAsync(Token));
                    Assert.Equal(1, reader.FieldCount);
                    DatabaseException failed;
                    if (readEveryRow)
                    {
                        Assert.True(await reader.ReadAsync(Token));
                        Assert.Equal(7, reader.GetInt32(0));
                        Assert.False(await reader.ReadAsync(Token));
                        Assert.Equal(2, Messages(writes).Count);
                        failed = await Assert.ThrowsAsync<DatabaseException>(() => reader.DisposeAsync().AsTask());
                    }
                    else
                    {
                        Assert.Equal(2, Messages(writes).Count);
                        failed = await Assert.ThrowsAsync<DatabaseException>(() => reader.NextResultAsync(Token).AsTask());
                        await reader.DisposeAsync();
                    }

                    Assert.False(failed.OutcomeUnknown);
                    Assert.Contains("Nothing of the batch was committed", failed.Message, StringComparison.Ordinal);
                    Assert.Equal(50000, Assert.IsType<DatabaseServerException>(failed.InnerException).ErrorNumber);
                    Assert.False(connection.IsBroken);
                },
                writes
            );
            Assert.Equal(
                [Begin, Commit, Rollback],
                Messages(writes).Where(m => m.Type == PacketType.SqlBatch).Select(m => BatchText(m.Payload.Span))
            );
        }
    }

    private static async Task AssertRolledBackAsync(TdsTokenBuilder response, int number, int index)
    {
        var writes = new List<ReadOnlyMemory<byte>>();
        await RunAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(BeginAnswer(First), cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(response, cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(RollbackAnswer(), cancellation);
            },
            async connection =>
            {
                writes.Clear();
                DatabaseServerException failed = await Assert.ThrowsAsync<DatabaseServerException>(() =>
                    InsertBatch(connection, 3).ExecuteAsync(Token).AsTask()
                );
                Assert.Equal(number, failed.ErrorNumber);
                Assert.Equal(index, failed.StatementIndex);
                Assert.False(failed.OutcomeUnknown);
                Assert.False(connection.IsBroken);
            },
            writes
        );

        // The rollback request goes out although the descriptor already reads 0: it turns implicit transactions off.
        IReadOnlyList<WrittenMessage> messages = Messages(writes);
        Assert.Equal(3, messages.Count);
        Assert.Equal(Rollback, BatchText(messages[2].Payload.Span));
        Assert.Equal(0, Descriptor(messages[2].Payload.Span));
    }

    private static DatabaseBatch InsertBatch(DatabaseConnection connection, int statements)
    {
        DatabaseBatch batch = connection.CreateBatch();
        for (int i = 0; i < statements; i++)
        {
            batch.Add("INSERT INTO t VALUES (@p0)").Add(i);
        }

        return batch;
    }

    // One sp_executesql call per statement, each counting one inserted row.
    private static TdsTokenBuilder InsertCalls(int calls)
    {
        var answer = new TdsTokenBuilder();
        for (int i = 0; i < calls; i++)
        {
            answer
                .Done(Count, 1, InsertCommand, DoneInProc)
                .ReturnStatus(0)
                .Done(i < calls - 1 ? More : (ushort)0, 0, kind: DoneProc);
        }

        return answer;
    }

    private static void AssertCalls(ReadOnlySpan<byte> payload, int calls)
    {
        Assert.True(payload[RequestWriter.AllHeadersLength..].StartsWith(Separated.AsSpan(1)));
        Assert.Equal(calls - 1, Occurrences(payload, Separated));
        Assert.Equal(0, Occurrences(payload, SeparatedOld));
        Assert.Equal(0, Occurrences(payload, SeparatedNoExecute));
    }

    private static int Occurrences(ReadOnlySpan<byte> payload, ReadOnlySpan<byte> sequence)
    {
        int found = 0;
        for (int at = payload.IndexOf(sequence); at >= 0; )
        {
            found++;
            int next = payload[(at + 1)..].IndexOf(sequence);
            at = next < 0 ? -1 : at + 1 + next;
        }

        return found;
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static TdsTokenBuilder BeginAnswer(long descriptor) =>
        new TdsTokenBuilder().EnvChange(EnvChangeType.BeginTransaction, Bytes(descriptor), []).Done(More, 0).Done(0, 0);

    private static TdsTokenBuilder CommitAnswer(long descriptor) =>
        new TdsTokenBuilder().Done(More, 0).EnvChange(EnvChangeType.CommitTransaction, [], Bytes(descriptor)).Done(0, 0);

    private static TdsTokenBuilder RollbackAnswer(long descriptor = 0)
    {
        var answer = new TdsTokenBuilder().Done(More, 0);
        if (descriptor != 0)
        {
            answer.EnvChange(EnvChangeType.RollbackTransaction, [], Bytes(descriptor));
        }

        return answer.Done(0, 0);
    }

    private static byte[] Bytes(long descriptor)
    {
        byte[] bytes = new byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(bytes, descriptor);
        return bytes;
    }

    private static long Descriptor(ReadOnlySpan<byte> payload) => BinaryPrimitives.ReadInt64LittleEndian(payload[10..]);

    private static string BatchText(ReadOnlySpan<byte> payload) => Encoding.Unicode.GetString(payload[22..]);

    private static async Task RunAsync(
        Func<SqlServerScriptedSession, CancellationToken, Task> afterLogin,
        Func<DatabaseConnection, Task> client,
        List<ReadOnlyMemory<byte>> writes
    )
    {
        await using SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.AcceptLoginAsync(cancellationToken: cancellation);
                await afterLogin(session, cancellation);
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
            Pooling = false,
            WriteObserver = bytes =>
            {
                lock (writes)
                {
                    writes.Add(bytes.ToArray());
                }
            },
        };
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
