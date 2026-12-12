using System.Buffers.Binary;
using System.Data;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;
using Darkraise.Data.Drivers.SqlServer.Protocol;
using Xunit;
using static Darkraise.Tests.Data.Drivers.SqlServer.TdsWrites;

namespace Darkraise.Tests.Data.Drivers.SqlServer;

public sealed class TransactionTests
{
    private const ushort More = 0x0001;
    private const ushort DoneError = 0x0002;
    private const ushort Count = 0x0010;
    private const ushort InsertCommand = 0xC3;
    private const long First = 0x0102030405060708;
    private const long Second = 0x1112131415161718;

    private const string Begin = "SET TRANSACTION ISOLATION LEVEL SERIALIZABLE; BEGIN TRANSACTION; SET IMPLICIT_TRANSACTIONS ON";
    private const string BeginUnspecified = "BEGIN TRANSACTION; SET IMPLICIT_TRANSACTIONS ON";
    private const string Commit =
        "SET IMPLICIT_TRANSACTIONS OFF; SET TRANSACTION ISOLATION LEVEL READ COMMITTED; COMMIT TRANSACTION";
    private const string Rollback =
        "SET IMPLICIT_TRANSACTIONS OFF; SET TRANSACTION ISOLATION LEVEL READ COMMITTED; IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION";
    private const string RollbackUnspecified = "SET IMPLICIT_TRANSACTIONS OFF; IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION";

    [Fact]
    public async Task Request_order()
    {
        var writes = new List<ReadOnlyMemory<byte>>();
        await RunAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(BeginAnswer(First), cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(new TdsTokenBuilder().Done(Count, 1, InsertCommand), cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(EndAnswer(EnvChangeType.CommitTransaction, First, statements: 3), cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(BeginAnswer(Second, statements: 2), cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(EndAnswer(EnvChangeType.RollbackTransaction, Second, statements: 2), cancellation);
            },
            async connection =>
            {
                writes.Clear();
                DatabaseTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable, Token);
                Assert.Equal(1, await connection.CreateCommand("INSERT INTO t VALUES (1)").ExecuteAsync(Token));
                await transaction.CommitAsync(Token);
                DatabaseTransaction second = await connection.BeginTransactionAsync(IsolationLevel.Unspecified, Token);
                await second.RollbackAsync(Token);
                Assert.False(connection.IsBroken);
            },
            writes
        );

        IReadOnlyList<WrittenMessage> messages = Messages(writes);
        Assert.Equal(
            [Begin, "INSERT INTO t VALUES (1)", Commit, BeginUnspecified, RollbackUnspecified],
            messages.Select(m => BatchText(m.Payload.Span))
        );
        Assert.Equal([0, First, First, 0, Second], messages.Select(m => Descriptor(m.Payload.Span)));
    }

    // A commit or rollback refused before its request is sent leaves the transaction open: it can still end, and the
    // connection never runs a command inside a transaction it no longer tracks.
    [Fact]
    public async Task Refused_end_keeps_the_transaction()
    {
        var writes = new List<ReadOnlyMemory<byte>>();
        await RunAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(BeginAnswer(First), cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(EndAnswer(EnvChangeType.CommitTransaction, First, statements: 3), cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(BeginAnswer(Second), cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(EndAnswer(EnvChangeType.RollbackTransaction, Second, statements: 3), cancellation);
            },
            async connection =>
            {
                writes.Clear();
                using var cancelled = new CancellationTokenSource();
                await cancelled.CancelAsync();

                DatabaseTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable, Token);
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => transaction.CommitAsync(cancelled.Token).AsTask());
                await transaction.CommitAsync(Token);

                DatabaseTransaction second = await connection.BeginTransactionAsync(IsolationLevel.Serializable, Token);
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second.RollbackAsync(cancelled.Token).AsTask());
                await second.DisposeAsync();
                Assert.False(connection.IsBroken);
            },
            writes
        );

        IReadOnlyList<WrittenMessage> messages = Messages(writes);
        Assert.Equal([Begin, Commit, Begin, Rollback], messages.Select(m => BatchText(m.Payload.Span)));
        Assert.Equal([0, First, 0, Second], messages.Select(m => Descriptor(m.Payload.Span)));
    }

    [Fact]
    public async Task Incomplete_end_and_begin()
    {
        foreach (bool settles in new[] { true, false })
        {
            // A begin request stopped by an error after BEGIN TRANSACTION ran: one rollback request follows.
            var writes = new List<ReadOnlyMemory<byte>>();
            await RunAsync(
                async (session, cancellation) =>
                {
                    await session.ReadMessageAsync(cancellation);
                    await session.SendAsync(
                        new TdsTokenBuilder()
                            .Done(More, 0)
                            .EnvChange(EnvChangeType.BeginTransaction, Bytes(First), [])
                            .Done(More, 0)
                            .Error(1205, 51, 13, "deadlocked")
                            .Done(DoneError, 0),
                        cancellation
                    );
                    await session.ReadMessageAsync(cancellation);
                    await session.SendAsync(RollbackAnswer(First, settles), cancellation);
                },
                async connection =>
                {
                    writes.Clear();
                    DatabaseServerException error = await Assert.ThrowsAsync<DatabaseServerException>(() =>
                        connection.BeginTransactionAsync(IsolationLevel.Serializable, Token).AsTask()
                    );
                    Assert.Equal(1205, error.ErrorNumber);
                    Assert.Equal(!settles, connection.IsBroken);
                },
                writes
            );
            Assert.Equal([Begin, Rollback], Messages(writes).Select(m => BatchText(m.Payload.Span)));

            // A commit request stopped by an error before its COMMIT ran, the descriptor still set: one rollback request
            // follows, and nothing was committed.
            writes = [];
            await RunAsync(
                async (session, cancellation) =>
                {
                    await session.ReadMessageAsync(cancellation);
                    await session.SendAsync(BeginAnswer(First), cancellation);
                    await session.ReadMessageAsync(cancellation);
                    await session.SendAsync(
                        new TdsTokenBuilder().Done(More, 0).Error(50000, 1, 16, "refused").Done(DoneError, 0),
                        cancellation
                    );
                    await session.ReadMessageAsync(cancellation);
                    await session.SendAsync(RollbackAnswer(First, settles), cancellation);
                },
                async connection =>
                {
                    DatabaseTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable, Token);
                    writes.Clear();
                    DatabaseException failed = await Assert.ThrowsAsync<DatabaseException>(() =>
                        transaction.CommitAsync(Token).AsTask()
                    );
                    Assert.Contains("Nothing was committed", failed.Message, StringComparison.Ordinal);
                    Assert.False(failed.OutcomeUnknown);
                    Assert.Equal(50000, Assert.IsType<DatabaseServerException>(failed.InnerException).ErrorNumber);
                    Assert.Equal(!settles, connection.IsBroken);
                },
                writes
            );
            Assert.Equal([Commit, Rollback], Messages(writes).Select(m => BatchText(m.Payload.Span)));
        }

        // A COMMIT that leaves the transaction open (a caller's nested BEGIN TRANSACTION): no commit ENVCHANGE.
        await RunAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(BeginAnswer(First), cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(new TdsTokenBuilder().Done(More, 0).Done(More, 0).Done(0, 0), cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(RollbackAnswer(First, settles: true), cancellation);
            },
            async connection =>
            {
                DatabaseTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable, Token);
                DatabaseException nested = await Assert.ThrowsAsync<DatabaseException>(() =>
                    transaction.CommitAsync(Token).AsTask()
                );
                Assert.Contains("@@TRANCOUNT above 1", nested.Message, StringComparison.Ordinal);
                Assert.False(nested.OutcomeUnknown);
                Assert.False(connection.IsBroken);
            }
        );
    }

    [Theory]
    [InlineData(EnvChangeType.RollbackTransaction, false, "rolled back by the server at statement 1")]
    [InlineData(EnvChangeType.CommitTransaction, true, "committed by the caller's statement 1")]
    [InlineData(EnvChangeType.TransactionEnded, true, "ended by the server at statement 1")]
    public async Task Lost_states(byte type, bool outcomeUnknown, string state)
    {
        var writes = new List<ReadOnlyMemory<byte>>();
        await RunAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(BeginAnswer(First), cancellation);
                await session.ReadMessageAsync(cancellation);
                var answer = new TdsTokenBuilder().Done((ushort)(More | Count), 1, InsertCommand);
                if (type == EnvChangeType.RollbackTransaction)
                {
                    answer.Error(1205, 51, 13, "deadlocked");
                }

                answer
                    .EnvChange(type, [], Bytes(First))
                    .Done(type == EnvChangeType.RollbackTransaction ? DoneError : (ushort)0, 0);
                await session.SendAsync(answer, cancellation);
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(RollbackAnswer(0, settles: true), cancellation);
            },
            async connection =>
            {
                DatabaseTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable, Token);
                DatabaseCommand command = connection.CreateCommand("INSERT INTO t VALUES (1); COMMIT");
                if (type == EnvChangeType.RollbackTransaction)
                {
                    DatabaseServerException deadlock = await Assert.ThrowsAsync<DatabaseServerException>(() =>
                        command.ExecuteAsync(Token).AsTask()
                    );
                    Assert.True(deadlock.IsTransient);
                }
                else
                {
                    await command.ExecuteAsync(Token);
                }

                Assert.True(transaction.IsLost);
                writes.Clear();
                InvalidOperationException refused = Assert.Throws<InvalidOperationException>(() =>
                    connection.CreateCommand("SELECT 1").ExecuteAsync(Token).AsTask().GetAwaiter().GetResult()
                );
                Assert.Contains(state, refused.Message, StringComparison.Ordinal);
                DatabaseException commit = await Assert.ThrowsAsync<DatabaseException>(() =>
                    transaction.CommitAsync(Token).AsTask()
                );
                Assert.Equal(outcomeUnknown, commit.OutcomeUnknown);
                Assert.Equal(type == EnvChangeType.RollbackTransaction, commit.IsTransient);
                Assert.Contains(state, commit.Message, StringComparison.Ordinal);
                Assert.Empty(writes);
                await transaction.RollbackAsync(Token);
                Assert.False(connection.IsBroken);
            },
            writes
        );
        Assert.Equal([Rollback], Messages(writes).Select(m => BatchText(m.Payload.Span)));
    }

    [Theory]
    [InlineData(EnvChangeType.EnlistDtcTransaction)]
    [InlineData(EnvChangeType.DefectTransaction)]
    [InlineData(EnvChangeType.PromoteTransaction)]
    [InlineData(EnvChangeType.TransactionManagerAddress)]
    public async Task Distributed_types_break(byte type)
    {
        await RunAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(new TdsTokenBuilder().EnvChange(type, Bytes(First), []).Done(0, 0), cancellation);
            },
            async connection =>
            {
                DatabaseProtocolException broken = await Assert.ThrowsAsync<DatabaseProtocolException>(() =>
                    connection.CreateCommand("SELECT 1").ExecuteAsync(Token).AsTask()
                );
                Assert.Contains($"type {type}", broken.Message, StringComparison.Ordinal);
                Assert.True(connection.IsBroken);
            }
        );
    }

    [Fact]
    public async Task Begin_refusals()
    {
        var writes = new List<ReadOnlyMemory<byte>>();
        await RunAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(
                    new TdsTokenBuilder().EnvChange(EnvChangeType.BeginTransaction, Bytes(First), []).Done(0, 0),
                    cancellation
                );
            },
            async connection =>
            {
                writes.Clear();
                await Assert.ThrowsAsync<NotSupportedException>(() =>
                    connection.BeginTransactionAsync(IsolationLevel.Chaos, Token).AsTask()
                );
                Assert.Empty(writes);

                // A caller's raw BEGIN TRANSACTION leaves the tracked descriptor set.
                await connection.CreateCommand("BEGIN TRANSACTION").ExecuteAsync(Token);
                writes.Clear();
                await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, Token).AsTask()
                );
                Assert.Empty(writes);
            },
            writes
        );
    }

    [Fact]
    public async Task Answers_out_of_step_fail_as_protocol_errors()
    {
        const ushort Attention = 0x0020;

        // An attention acknowledgement the driver never asked for, ending the begin request's answer.
        await RunAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(
                    new TdsTokenBuilder()
                        .Done(More, 0)
                        .EnvChange(EnvChangeType.BeginTransaction, Bytes(First), [])
                        .Done(More, 0)
                        .Done(Attention, 0),
                    cancellation
                );
            },
            async connection =>
            {
                await Assert.ThrowsAsync<DatabaseProtocolException>(() =>
                    connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, Token).AsTask()
                );
                Assert.True(connection.IsBroken);
            }
        );

        // The same in a command's answer.
        await RunAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(new TdsTokenBuilder().Done(Attention, 0), cancellation);
            },
            async connection =>
            {
                await Assert.ThrowsAsync<DatabaseProtocolException>(() =>
                    connection.CreateCommand("UPDATE t SET v = 1").ExecuteAsync(Token).AsTask()
                );
                Assert.True(connection.IsBroken);
            }
        );

        // A token after the final DONE of an answer: the next request finds the message unfinished.
        await RunAsync(
            async (session, cancellation) =>
            {
                await session.ReadMessageAsync(cancellation);
                await session.SendAsync(new TdsTokenBuilder().Done(Count, 1, InsertCommand).Done(0, 0), cancellation);
                await session.ReadMessageAsync(cancellation);
            },
            async connection =>
            {
                Assert.Equal(1, await connection.CreateCommand("INSERT INTO t VALUES (1)").ExecuteAsync(Token));
                await Assert.ThrowsAsync<DatabaseProtocolException>(() =>
                    connection.CreateCommand("INSERT INTO t VALUES (2)").ExecuteAsync(Token).AsTask()
                );
                Assert.True(connection.IsBroken);
            }
        );
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // The begin request's answer: a DONE per statement, the BEGIN TRANSACTION's carrying the begin ENVCHANGE before it.
    private static TdsTokenBuilder BeginAnswer(long descriptor, int statements = 3)
    {
        var answer = new TdsTokenBuilder();
        if (statements == 3)
        {
            answer.Done(More, 0);
        }

        return answer.EnvChange(EnvChangeType.BeginTransaction, Bytes(descriptor), []).Done(More, 0).Done(0, 0);
    }

    private static TdsTokenBuilder EndAnswer(byte type, long descriptor, int statements)
    {
        var answer = new TdsTokenBuilder();
        for (int i = 0; i < statements - 1; i++)
        {
            answer.Done(More, 0);
        }

        return answer.EnvChange(type, [], Bytes(descriptor)).Done(0, 0);
    }

    private static TdsTokenBuilder RollbackAnswer(long descriptor, bool settles)
    {
        var answer = new TdsTokenBuilder().Done(More, 0).Done(More, 0);
        if (settles && descriptor != 0)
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
        List<ReadOnlyMemory<byte>>? writes = null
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
            // A busy runner can delay the scripted acknowledgement past the 2 s default and break the connection.
            CancellationTimeout = TimeSpan.FromSeconds(30),
            Pooling = false,
        };
        if (writes is not null)
        {
            options.WriteObserver = bytes =>
            {
                lock (writes)
                {
                    writes.Add(bytes.ToArray());
                }
            };
        }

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
