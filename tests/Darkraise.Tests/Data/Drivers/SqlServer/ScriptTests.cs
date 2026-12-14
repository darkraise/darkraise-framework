using System.Buffers.Binary;
using System.Data;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;
using Darkraise.Data.Drivers.SqlServer.Protocol;
using Xunit;
using static Darkraise.Tests.Data.Drivers.SqlServer.TdsWrites;

namespace Darkraise.Tests.Data.Drivers.SqlServer;

public sealed class ScriptTests
{
    private const ushort More = 0x0001;
    private const ushort DoneError = 0x0002;
    private const ushort Count = 0x0010;
    private const ushort InsertCommand = 0xC3;
    private const ushort UpdateCommand = 0xC5;
    private const byte DoneProc = 0xFE;
    private const byte DoneInProc = 0xFF;
    private const long First = 0x0102030405060708;

    private const string Begin = "BEGIN TRANSACTION; SET IMPLICIT_TRANSACTIONS ON";
    private const string Commit = "SET IMPLICIT_TRANSACTIONS OFF; COMMIT TRANSACTION";
    private const string Rollback = "SET IMPLICIT_TRANSACTIONS OFF; IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION";
    private const string Script = "INSERT INTO t VALUES (1), (2); SET NOCOUNT OFF; UPDATE t SET v = 1 WHERE id = 1";

    [Fact]
    public async Task Script_wrap()
    {
        // Outside a transaction: the begin request, the script as one SQL batch, the commit request; a count-less
        // statement adds 0 to the sum.
        var writes = new List<ReadOnlyMemory<byte>>();
        await RunAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(BeginAnswer(First), cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(ScriptAnswer(), cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(CommitAnswer(First), cancellation);
            },
            async connection =>
            {
                writes.Clear();
                Assert.Equal(3, await connection.ExecuteScriptAsync(Script, Token));
                Assert.False(connection.IsBroken);
            },
            writes
        );
        IReadOnlyList<WrittenMessage> messages = Messages(writes);
        Assert.Equal<byte>([PacketType.SqlBatch, PacketType.SqlBatch, PacketType.SqlBatch], messages.Select(m => m.Type));
        Assert.Equal([Begin, Script, Commit], messages.Select(m => BatchText(m.Payload.Span)));
        Assert.Equal([0, First, First], messages.Select(m => Descriptor(m.Payload.Span)));

        // One statement outside a transaction: still the wrap.
        writes = [];
        await RunAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(BeginAnswer(First), cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(new TdsTokenBuilder().Done(Count, 2, InsertCommand), cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(CommitAnswer(First), cancellation);
            },
            async connection =>
            {
                writes.Clear();
                Assert.Equal(2, await connection.ExecuteScriptAsync("INSERT INTO t VALUES (1), (2)", Token));
            },
            writes
        );
        Assert.Equal([Begin, "INSERT INTO t VALUES (1), (2)", Commit], Messages(writes).Select(m => BatchText(m.Payload.Span)));

        // A failing statement: the rollback request, and the server's error with no statement index.
        writes = [];
        await RunAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(BeginAnswer(First), cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(
                    new TdsTokenBuilder()
                        .Done(More | Count, 1, InsertCommand)
                        .Error(2627, 1, 14, "duplicate")
                        .Done(More | DoneError, 0, InsertCommand)
                        .Done(Count, 1, InsertCommand),
                    cancellation
                );
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(RollbackAnswer(First), cancellation);
            },
            async connection =>
            {
                writes.Clear();
                DatabaseServerException failed = await Assert.ThrowsAsync<DatabaseServerException>(() =>
                    connection.ExecuteScriptAsync(Script, Token).AsTask()
                );
                Assert.Equal(2627, failed.ErrorNumber);
                Assert.Null(failed.StatementIndex);
                Assert.False(failed.OutcomeUnknown);
                Assert.False(connection.IsBroken);
            },
            writes
        );
        Assert.Equal([Begin, Script, Rollback], Messages(writes).Select(m => BatchText(m.Payload.Span)));

        // Inside an explicit transaction: the script alone, carrying the transaction's descriptor.
        writes = [];
        await RunAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(BeginAnswer(First), cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(ScriptAnswer(), cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(CommitAnswer(First), cancellation);
            },
            async connection =>
            {
                DatabaseTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.Unspecified, Token);
                writes.Clear();
                Assert.Equal(3, await connection.ExecuteScriptAsync(Script, Token));
                WrittenMessage script = Assert.Single(Messages(writes));
                Assert.Equal(PacketType.SqlBatch, script.Type);
                Assert.Equal(Script, BatchText(script.Payload.Span));
                Assert.Equal(First, Descriptor(script.Payload.Span));
                await transaction.CommitAsync(Token);
            },
            writes
        );
    }

    [Fact]
    public async Task Multi_statement_outcome()
    {
        // Outside a transaction, a deadlock after a statement finished with a count: that statement's work stands.
        DatabaseServerException afterCount = await LoneCommandAsync(
            new TdsTokenBuilder()
                .Done(More | Count, 1, InsertCommand)
                .Error(1205, 51, 13, "deadlocked")
                .Done(DoneError, 0, UpdateCommand),
            parameterized: false
        );
        Assert.Equal(1205, afterCount.ErrorNumber);
        Assert.True(afterCount.OutcomeUnknown);
        Assert.False(afterCount.IsTransient);

        // The same through sp_executesql, whose statements end in DONEINPROC.
        DatabaseServerException inProc = await LoneCommandAsync(
            new TdsTokenBuilder()
                .Done(Count, 1, InsertCommand, DoneInProc)
                .Error(1205, 51, 13, "deadlocked")
                .Done(DoneError, 0, UpdateCommand, DoneInProc)
                .ReturnStatus(0)
                .Done(DoneError, 0, kind: DoneProc),
            parameterized: true
        );
        Assert.True(inProc.OutcomeUnknown);
        Assert.False(inProc.IsTransient);

        // No counted statement before the error: the deadlock stays transient.
        DatabaseServerException alone = await LoneCommandAsync(
            new TdsTokenBuilder().Done(More, 0).Error(1205, 51, 13, "deadlocked").Done(DoneError, 0, UpdateCommand),
            parameterized: false
        );
        Assert.True(alone.IsTransient);
        Assert.False(alone.OutcomeUnknown);

        // A count after the error does not make the outcome unknown.
        DatabaseServerException countAfter = await LoneCommandAsync(
            new TdsTokenBuilder()
                .Error(1205, 51, 13, "deadlocked")
                .Done(More | DoneError, 0, UpdateCommand)
                .Done(Count, 1, InsertCommand),
            parameterized: false
        );
        Assert.True(countAfter.IsTransient);
        Assert.False(countAfter.OutcomeUnknown);

        // Inside an explicit transaction the rule does not apply: the caller's rollback undoes the statement.
        var writes = new List<ReadOnlyMemory<byte>>();
        await RunAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(BeginAnswer(First), cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(
                    new TdsTokenBuilder()
                        .Done(More | Count, 1, InsertCommand)
                        .Error(50000, 1, 16, "refused")
                        .Done(DoneError, 0, UpdateCommand),
                    cancellation
                );
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(RollbackAnswer(First), cancellation);
            },
            async connection =>
            {
                DatabaseTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.Unspecified, Token);
                DatabaseServerException failed = await Assert.ThrowsAsync<DatabaseServerException>(() =>
                    connection.CreateCommand("INSERT INTO t VALUES (1); UPDATE t SET v = 1").ExecuteAsync(Token).AsTask()
                );
                Assert.False(failed.OutcomeUnknown);
                await transaction.RollbackAsync(Token);
            },
            writes
        );
    }

    private static async Task<DatabaseServerException> LoneCommandAsync(TdsTokenBuilder response, bool parameterized)
    {
        DatabaseServerException? failed = null;
        await RunAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(response, cancellation);
            },
            async connection =>
            {
                DatabaseCommand command = connection.CreateCommand("INSERT INTO t VALUES (1); UPDATE t SET v = 1");
                if (parameterized)
                {
                    command.Parameters.Add(1);
                }

                failed = await Assert.ThrowsAsync<DatabaseServerException>(() => command.ExecuteAsync(Token).AsTask());
                Assert.False(connection.IsBroken);
            },
            []
        );
        return failed!;
    }

    // Two counted statements around a count-less one, the last ending the response.
    private static TdsTokenBuilder ScriptAnswer() =>
        new TdsTokenBuilder().Done(More | Count, 2, InsertCommand).Done(More, 0).Done(Count, 1, UpdateCommand);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // The begin request of the wrap and of an explicit transaction without an isolation level: two statements.
    private static TdsTokenBuilder BeginAnswer(long descriptor) =>
        new TdsTokenBuilder().EnvChange(EnvChangeType.BeginTransaction, Bytes(descriptor), []).Done(More, 0).Done(0, 0);

    private static TdsTokenBuilder CommitAnswer(long descriptor) =>
        new TdsTokenBuilder().Done(More, 0).EnvChange(EnvChangeType.CommitTransaction, [], Bytes(descriptor)).Done(0, 0);

    private static TdsTokenBuilder RollbackAnswer(long descriptor) =>
        new TdsTokenBuilder().Done(More, 0).EnvChange(EnvChangeType.RollbackTransaction, [], Bytes(descriptor)).Done(0, 0);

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
