using System.Diagnostics;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;
using Darkraise.Data.Drivers.MySql.Protocol;
using Xunit;
using static Darkraise.Tests.Data.Drivers.MySql.MySqlScriptedStream;

namespace Darkraise.Tests.Data.Drivers.MySql;

public sealed class BatchTests
{
    private const byte ComQuery = 0x03;
    private const byte ComStmtPrepare = 0x16;
    private const byte ComStmtExecute = 0x17;
    private const byte ComStmtClose = 0x19;
    private const byte Long = 3;
    private const byte VarString = 253;
    private const ushort BinaryCharset = 63;

    // SERVER_STATUS_IN_TRANS: the wrap's transaction is open (autocommit is off inside the wrap).
    private const ushort InTransaction = 0x0001;
    private const ushort Autocommit = 0x0002;

    [Fact]
    public async Task Round_trips()
    {
        var writes = new List<byte[]>();
        byte[] script = Join(
            PrepareAnswer(1, parameters: 1),
            PrepareAnswer(2, parameters: 1),
            PrepareAnswer(3, parameters: 1),
            PrefixAnswers(),
            OkAnswer(1, InTransaction),
            OkAnswer(1, InTransaction),
            OkAnswer(1, InTransaction),
            CommitAnswers(),
            PrefixAnswers(),
            OkAnswer(1, InTransaction),
            OkAnswer(1, InTransaction),
            OkAnswer(1, InTransaction),
            CommitAnswers()
        );
        await using (MySqlConnection connection = Connection(script, writes))
        {
            for (int run = 0; run < 2; run++)
            {
                DatabaseBatch batch = connection.CreateBatch();
                batch.Add("INSERT INTO a VALUES (?)").Add(1);
                batch.Add("INSERT INTO b VALUES (?)").Add(2);
                batch.Add("INSERT INTO c VALUES (?)").Add(3);
                var affected = new List<long>();
                await using (RowReader reader = await batch.ExecuteReaderAsync())
                {
                    do
                    {
                        while (await reader.ReadAsync()) { }

                        affected.Add(reader.RecordsAffected);
                    } while (await reader.NextResultAsync());
                }

                Assert.Equal([1L, 1L, 1L], affected);
            }
        }

        Assert.Equal(5, writes.Count);
        Assert.Equal([ComStmtPrepare, ComStmtPrepare, ComStmtPrepare], Commands(writes[0]));
        Assert.Equal([ComQuery, ComQuery, ComStmtExecute, ComStmtExecute, ComStmtExecute], Commands(writes[1]));
        Assert.Equal(["SET autocommit=0", "START TRANSACTION"], Queries(writes[1]));
        Assert.Equal(["COMMIT", "ROLLBACK", "SET autocommit=1"], Queries(writes[2]));
        Assert.Equal([ComQuery, ComQuery, ComStmtExecute, ComStmtExecute, ComStmtExecute], Commands(writes[3]));
        Assert.Equal(["COMMIT", "ROLLBACK", "SET autocommit=1"], Queries(writes[4]));
    }

    [Fact]
    public async Task Unknown_handler_reruns_a_wrapped_batch_once()
    {
        var writes = new List<byte[]>();
        byte[] script = Join(
            PrepareAnswer(1, parameters: 1),
            PrepareAnswer(2, parameters: 1),
            PrefixAnswers(),
            OkAnswer(1, InTransaction),
            Err(1243),
            ProbeAnswer(InTransaction),
            RollbackAnswers(),
            PrepareAnswer(3, parameters: 1),
            PrefixAnswers(),
            OkAnswer(1, InTransaction),
            OkAnswer(1, InTransaction),
            CommitAnswers()
        );
        await using (MySqlConnection connection = Connection(script, writes))
        {
            DatabaseBatch batch = connection.CreateBatch();
            batch.Add("INSERT INTO a VALUES (?)").Add(1);
            batch.Add("INSERT INTO b VALUES (?)").Add(2);
            Assert.Equal(2, await batch.ExecuteAsync());
        }

        Assert.Equal([ComStmtPrepare, ComStmtPrepare], Commands(writes[0]));
        Assert.Equal([ComQuery, ComQuery, ComStmtExecute, ComStmtExecute], Commands(writes[1]));
        Assert.Equal(["DO 0", "ROLLBACK", "SET autocommit=1"], Queries(writes[2]));
        Assert.Equal([ComStmtPrepare], Commands(writes[3]));
        Assert.Equal("INSERT INTO b VALUES (?)", Encoding.UTF8.GetString(Payloads(writes[3])[0].AsSpan(1)));
        Assert.Equal([ComQuery, ComQuery, ComStmtExecute, ComStmtExecute], Commands(writes[4]));
        Assert.Equal(3u, ExecutedStatement(Payloads(writes[4])[3]));
        Assert.Equal(["COMMIT", "ROLLBACK", "SET autocommit=1"], Queries(writes[5]));
        Assert.Equal(6, writes.Count);

        // A second 1243 on the re-run surfaces.
        writes.Clear();
        byte[] twice = Join(
            PrepareAnswer(1, parameters: 1),
            PrepareAnswer(2, parameters: 1),
            PrefixAnswers(),
            OkAnswer(1, InTransaction),
            Err(1243),
            ProbeAnswer(InTransaction),
            RollbackAnswers(),
            PrepareAnswer(3, parameters: 1),
            PrefixAnswers(),
            OkAnswer(1, InTransaction),
            Err(1243),
            ProbeAnswer(InTransaction),
            RollbackAnswers()
        );
        await using (MySqlConnection connection = Connection(twice, writes))
        {
            DatabaseBatch batch = connection.CreateBatch();
            batch.Add("INSERT INTO a VALUES (?)").Add(1);
            batch.Add("INSERT INTO b VALUES (?)").Add(2);
            DatabaseServerException error = await Assert.ThrowsAsync<DatabaseServerException>(() =>
                batch.ExecuteAsync().AsTask()
            );
            Assert.Equal(1243, error.ErrorNumber);
            Assert.Equal(1, error.StatementIndex);
            Assert.False(connection.IsBroken);
        }

        Assert.Equal(["DO 0", "ROLLBACK", "SET autocommit=1"], Queries(writes[^1]));
    }

    [Fact]
    public async Task Failed_statement_index_and_no_rows()
    {
        var writes = new List<byte[]>();
        byte[] script = Join(
            PrepareAnswer(1, parameters: 1),
            PrefixAnswers(),
            OkAnswer(1, InTransaction),
            Err(1062),
            OkAnswer(1, InTransaction),
            RollbackAnswers(),
            OkAnswer()
        );
        await using (MySqlConnection connection = Connection(script, writes))
        {
            DatabaseBatch batch = connection.CreateBatch();
            for (int i = 0; i < 3; i++)
            {
                batch.Add("INSERT INTO t VALUES (?)").Add(i);
            }

            DatabaseServerException error = await Assert.ThrowsAsync<DatabaseServerException>(() =>
                batch.ExecuteAsync().AsTask()
            );
            Assert.Equal(1, error.StatementIndex);
            Assert.Equal(1062, error.ErrorNumber);
            Assert.False(error.OutcomeUnknown);

            // Every answer was read before the error surfaced: the connection is idle.
            Assert.Empty(await connection.QueryTextAsync("DO 0", CancellationToken.None));
        }

        Assert.Equal([ComStmtPrepare], Commands(writes[0]));
        Assert.Equal([ComQuery, ComQuery, ComStmtExecute, ComStmtExecute, ComStmtExecute], Commands(writes[1]));
        Assert.Equal(["ROLLBACK", "SET autocommit=1"], Queries(writes[2]));
    }

    [Fact]
    public async Task Implicit_commit_before_failure_is_outcome_unknown()
    {
        var writes = new List<byte[]>();
        byte[] script = Join(
            PrepareAnswer(1),
            PrepareAnswer(2, parameters: 1),
            PrefixAnswers(),
            // CREATE TABLE committed the wrap's transaction: no SERVER_STATUS_IN_TRANS.
            OkAnswer(0, 0),
            Err(1146),
            RollbackAnswers()
        );
        await using (MySqlConnection connection = Connection(script, writes))
        {
            DatabaseBatch batch = connection.CreateBatch();
            batch.Add("CREATE TABLE t (id INT)");
            batch.Add("INSERT INTO missing VALUES (?)").Add(1);
            DatabaseServerException error = await Assert.ThrowsAsync<DatabaseServerException>(() =>
                batch.ExecuteAsync().AsTask()
            );
            Assert.Equal(1, error.StatementIndex);
            Assert.True(error.OutcomeUnknown);
            Assert.False(error.IsTransient);
        }

        Assert.Equal(["ROLLBACK", "SET autocommit=1"], Queries(writes[^1]));
    }

    // A DDL statement commits the wrap's transaction before it runs, and its ERR carries no status: with no answer
    // behind it, the DO 0 leading the rolling-back write tells whether the transaction survived the error. Without
    // SERVER_STATUS_IN_TRANS the INSERT before it may stand, so a lock wait timeout is no longer transient.
    [Theory]
    [InlineData(InTransaction, false)]
    [InlineData(Autocommit, true)]
    public async Task Failure_that_ended_the_wrap_is_outcome_unknown(ushort probeStatus, bool committedBefore)
    {
        var writes = new List<byte[]>();
        byte[] script = Join(
            PrepareAnswer(1, parameters: 1),
            PrepareAnswer(2),
            PrefixAnswers(),
            OkAnswer(1, InTransaction),
            Err(1205),
            ProbeAnswer(probeStatus),
            RollbackAnswers()
        );
        await using (MySqlConnection connection = Connection(script, writes))
        {
            DatabaseBatch batch = connection.CreateBatch();
            batch.Add("INSERT INTO orders VALUES (?)").Add(1);
            batch.Add("ALTER TABLE t ADD c INT");
            DatabaseServerException error = await Assert.ThrowsAsync<DatabaseServerException>(() =>
                batch.ExecuteAsync().AsTask()
            );
            Assert.Equal(1, error.StatementIndex);
            Assert.Equal(1205, error.ErrorNumber);
            Assert.Equal(committedBefore, error.OutcomeUnknown);
            Assert.Equal(!committedBefore, error.IsTransient);
            Assert.False(connection.IsBroken);
        }

        Assert.Equal(["DO 0", "ROLLBACK", "SET autocommit=1"], Queries(writes[^1]));
    }

    // The ALTER may have committed the INSERT before it failed, and the server leaves before any answer settles it.
    [Fact]
    public async Task Failure_the_server_leaves_unsettled_is_outcome_unknown()
    {
        byte[] script = Join(
            PrepareAnswer(1, parameters: 1),
            PrepareAnswer(2),
            PrepareAnswer(3),
            PrefixAnswers(),
            OkAnswer(1, InTransaction),
            Err(1205),
            Err(1053)
        );
        await using MySqlConnection connection = Connection(script, []);
        DatabaseBatch batch = connection.CreateBatch();
        batch.Add("INSERT INTO orders VALUES (?)").Add(1);
        batch.Add("ALTER TABLE t ADD c INT");
        batch.Add("DO 1");

        DatabaseServerException error = await Assert.ThrowsAsync<DatabaseServerException>(() => batch.ExecuteAsync().AsTask());

        Assert.Equal(1205, error.ErrorNumber);
        Assert.True(error.OutcomeUnknown);
        Assert.False(error.IsTransient);
        Assert.True(connection.IsBroken);
    }

    [Fact]
    public async Task Early_disposed_reader_closes_the_wrap()
    {
        foreach (bool secondFails in new[] { false, true })
        {
            var writes = new List<byte[]>();
            byte[] script = Join(
                PrepareAnswer(1, columns: [Column("v", Long)]),
                PrepareAnswer(2, parameters: 1),
                PrefixAnswers(),
                BinaryRows([Column("v", Long)], [BinaryLong(1), BinaryLong(2), BinaryLong(3)]),
                secondFails ? Join(Err(1062), ProbeAnswer(InTransaction)) : OkAnswer(1, InTransaction),
                secondFails ? RollbackAnswers() : CommitAnswers()
            );
            await using (MySqlConnection connection = Connection(script, writes))
            {
                DatabaseBatch batch = connection.CreateBatch();
                batch.Add("SELECT v FROM t");
                batch.Add("INSERT INTO t VALUES (?)").Add(4);
                RowReader reader = await batch.ExecuteReaderAsync();
                Assert.True(await reader.ReadAsync());
                Assert.Equal(1, reader.GetInt32(0));
                await reader.DisposeAsync();
                Assert.False(connection.IsBroken);
            }

            Assert.Equal(
                secondFails ? ["DO 0", "ROLLBACK", "SET autocommit=1"] : ["COMMIT", "ROLLBACK", "SET autocommit=1"],
                Queries(writes[^1])
            );
        }
    }

    [Fact]
    public async Task Commit_lost_in_an_early_dispose_is_outcome_unknown()
    {
        var writes = new List<byte[]>();
        byte[] script = Join(
            PrepareAnswer(1, columns: [Column("v", Long)]),
            PrepareAnswer(2, parameters: 1),
            PrefixAnswers(),
            BinaryRows([Column("v", Long)], [BinaryLong(1), BinaryLong(2)]),
            OkAnswer(1, InTransaction)
        );
        var options = new MySqlSourceOptions
        {
            Server = "localhost",
            UserId = "u",
            SslMode = MySqlSslMode.None,
            CancellationTimeout = TimeSpan.FromSeconds(1),
            WriteObserver = bytes => writes.Add(bytes.ToArray()),
        };
        await using (MySqlConnection connection = MySqlConnection.ForStream(new SilentAfterScript(script), options))
        {
            DatabaseBatch batch = connection.CreateBatch();
            batch.Add("SELECT v FROM t");
            batch.Add("INSERT INTO t VALUES (?)").Add(3);
            RowReader reader = await batch.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());

            // The COMMIT is sent and its answer never comes: the dispose cannot say whether the batch committed.
            DatabaseException lost = await Assert.ThrowsAsync<DatabaseTimeoutException>(() => reader.DisposeAsync().AsTask());
            Assert.True(lost.OutcomeUnknown);
            Assert.False(lost.IsTransient);
            Assert.True(connection.IsBroken);
        }

        Assert.Equal(["COMMIT", "ROLLBACK", "SET autocommit=1"], Queries(writes[^1]));
    }

    [Fact]
    public async Task Streams_large_batches()
    {
        const int statements = 4;
        const int rows = 1200;
        string parameter = new('p', 300 * 1024);
        byte[] value = Encoding.ASCII.GetBytes(new string('v', 1000));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        long received = 0;
        await using (
            MySqlScriptedServer server = await MySqlScriptedServer.StartAsync(
                async (session, cancellation) =>
                {
                    await session.AcceptLoginAsync(cancellationToken: cancellation);
                    await session.ReadPacketAsync(cancellation);
                    await session.SendPacketAsync(PreparePayload(1, columns: 1, parameters: 1), cancellation);
                    await session.SendPacketAsync(Column("?", VarString), cancellation);
                    await session.SendPacketAsync(Column("v", VarString), cancellation);
                    await session.ReadPacketAsync(cancellation);
                    await session.SendOkAsync(0, cancellationToken: cancellation);
                    await session.ReadPacketAsync(cancellation);
                    await session.SendOkAsync(InTransaction, cancellationToken: cancellation);
                    for (int i = 0; i < statements; i++)
                    {
                        received += (await session.ReadPacketAsync(cancellation))!.Length;

                        // The first answer goes out whole before the rest of the batch is read.
                        await session.SendPacketAsync(LengthEncoded(1), cancellation);
                        await session.SendPacketAsync(Column("v", VarString), cancellation);
                        for (int r = 0; r < (i == 0 ? rows : 1); r++)
                        {
                            await session.SendPacketAsync(Join([0, 0], LengthEncoded((ulong)value.Length), value), cancellation);
                        }

                        await session.SendPacketAsync(EndOfRows(InTransaction), cancellation);
                    }

                    for (int i = 0; i < 3; i++)
                    {
                        await session.ReadPacketAsync(cancellation);
                        await session.SendOkAsync(i == 2 ? Autocommit : (ushort)0, cancellationToken: cancellation);
                    }

                    await session.ReadPacketAsync(cancellation);
                },
                new MySqlScriptedServerOptions { SocketBufferSize = 8192 }
            )
        )
        {
            MySqlSourceOptions options = ServerOptions(server.Port);
            options.SocketBufferSize = 8192;
            await using var source = new MySqlSource(options);
            DatabaseConnection connection = await source.OpenConnectionAsync(timeout.Token);
            await using (connection)
            {
                DatabaseBatch batch = connection.CreateBatch();
                for (int i = 0; i < statements; i++)
                {
                    batch.Add("SELECT ?").Add(parameter);
                }

                int read = 0;
                RowReader reader = await batch.ExecuteReaderAsync(timeout.Token).AsTask().WaitAsync(timeout.Token);
                await using (reader)
                {
                    do
                    {
                        while (await reader.ReadAsync(timeout.Token))
                        {
                            Assert.Equal(value.Length, reader.GetString(0).Length);
                            read++;
                        }
                    } while (await reader.NextResultAsync(timeout.Token));
                }

                Assert.Equal(rows + statements - 1, read);
            }

            await server.WhenScriptsCompleteAsync().WaitAsync(timeout.Token);
            Assert.True(received > 1024 * 1024, $"the batch sent {received} bytes");
        }

        // A server that never reads: the write stops at the command timeout.
        await using (
            MySqlScriptedServer server = await MySqlScriptedServer.StartAsync(
                async (session, cancellation) =>
                {
                    await session.AcceptLoginAsync(cancellationToken: cancellation);
                    await session.ReadPacketAsync(cancellation);
                    await session.SendPacketAsync(PreparePayload(1, columns: 1, parameters: 1), cancellation);
                    await session.SendPacketAsync(Column("?", VarString), cancellation);
                    await session.SendPacketAsync(Column("v", VarString), cancellation);
                    await Task.Delay(Timeout.Infinite, cancellation);
                },
                new MySqlScriptedServerOptions { SocketBufferSize = 8192 }
            )
        )
        {
            MySqlSourceOptions options = ServerOptions(server.Port);
            options.SocketBufferSize = 8192;
            options.DefaultCommandTimeout = TimeSpan.FromSeconds(1);
            await using var source = new MySqlSource(options);
            DatabaseConnection connection = await source.OpenConnectionAsync(timeout.Token);
            await using (connection)
            {
                DatabaseBatch batch = connection.CreateBatch();
                for (int i = 0; i < statements; i++)
                {
                    batch.Add("SELECT ?").Add(parameter);
                }

                var clock = Stopwatch.StartNew();
                await Assert.ThrowsAsync<DatabaseTimeoutException>(() =>
                    batch.ExecuteAsync(timeout.Token).AsTask().WaitAsync(timeout.Token)
                );
                Assert.InRange(clock.Elapsed, TimeSpan.FromSeconds(0.9), TimeSpan.FromSeconds(30));
            }
        }
    }

    [Fact]
    public async Task Statements_beyond_the_cache_close_after_the_batch()
    {
        var writes = new List<byte[]>();
        byte[] script = Join(
            PrepareAnswer(1),
            PrepareAnswer(2),
            PrepareAnswer(3),
            PrepareAnswer(4),
            PrefixAnswers(),
            OkAnswer(0, InTransaction),
            OkAnswer(0, InTransaction),
            OkAnswer(0, InTransaction),
            OkAnswer(0, InTransaction),
            CommitAnswers()
        );
        await using (MySqlConnection connection = Connection(script, writes, maxAutoPrepare: 2))
        {
            DatabaseBatch batch = connection.CreateBatch();
            for (int i = 1; i <= 4; i++)
            {
                batch.Add($"DO {i}");
            }

            await batch.ExecuteAsync();
            Assert.Equal(2, connection.Statements.Count);
        }

        Assert.Equal([ComStmtPrepare, ComStmtPrepare, ComStmtPrepare, ComStmtPrepare], Commands(writes[0]));
        Assert.Equal([ComQuery, ComQuery, ComStmtExecute, ComStmtExecute, ComStmtExecute, ComStmtExecute], Commands(writes[1]));
        Assert.Equal([1u, 2u, 3u, 4u], Payloads(writes[1])[2..].Select(ExecutedStatement));
        Assert.Equal([ComStmtClose, ComStmtClose, ComQuery, ComQuery, ComQuery], Commands(writes[2]));
        Assert.Equal([1u, 2u], Payloads(writes[2])[..2].Select(p => BitConverter.ToUInt32(p, 1)));
    }

    [Fact]
    public async Task Size_limits_before_io()
    {
        // 65,536 parameters: the 65,536th is refused when it is added.
        MySqlConnection idle = Connection(OkAnswer(), []);
        await using (idle)
        {
            ParameterWriter many = idle.CreateBatch().Add("SELECT 1");
            for (int i = 0; i < 65535; i++)
            {
                many.AddNull();
            }

            ArgumentException tooMany = Assert.Throws<ArgumentException>(() => many.AddNull());
            Assert.Contains("65535", tooMany.Message, StringComparison.Ordinal);
        }

        // A packet above max_allowed_packet (1,024 here) is refused before any write; the connection stays usable.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await using (
            MySqlScriptedServer server = await MySqlScriptedServer.StartAsync(
                async (session, cancellation) =>
                {
                    await session.AcceptLoginAsync(["1", "1024", "0"], cancellation);
                    await session.ReadPacketAsync(cancellation);
                    await session.SendPacketAsync(PreparePayload(1, columns: 0, parameters: 1), cancellation);
                    await session.SendPacketAsync(Column("?", VarString), cancellation);
                    await session.ReadPacketAsync(cancellation);
                    await session.SendOkAsync(InTransaction | Autocommit, affected: 1, cancellationToken: cancellation);
                    await session.ReadPacketAsync(cancellation);
                },
                new MySqlScriptedServerOptions()
            )
        )
        {
            var writes = new List<byte[]>();
            MySqlSourceOptions options = ServerOptions(server.Port);
            options.WriteObserver = bytes => writes.Add(bytes.ToArray());
            await using var source = new MySqlSource(options);
            DatabaseConnection connection = await source.OpenConnectionAsync(timeout.Token);
            await using (connection)
            {
                int before = writes.Count;
                DatabaseBatch large = connection.CreateBatch();
                large.Add("INSERT INTO t VALUES (?)").Add(new string('x', 2000));
                large.Add("INSERT INTO t VALUES (?)").Add("small");
                ArgumentException refused = await Assert.ThrowsAsync<ArgumentException>(() =>
                    large.ExecuteAsync(timeout.Token).AsTask()
                );
                Assert.Contains("max_allowed_packet", refused.Message, StringComparison.Ordinal);
                Assert.Contains("1024", refused.Message, StringComparison.Ordinal);
                Assert.Equal(before, writes.Count);

                DatabaseBatch small = connection.CreateBatch();
                small.Add("INSERT INTO t VALUES (?)").Add("small");
                Assert.Equal(1, await small.ExecuteAsync(timeout.Token));
            }

            await server.WhenScriptsCompleteAsync().WaitAsync(timeout.Token);
        }

        // An ERR 1153 that still arrives: the server closed the connection, so the statements behind it fail.
        byte[] script = Join(PrepareAnswer(1, parameters: 1), PrefixAnswers(), Err(1153));
        await using (MySqlConnection connection = Connection(script, []))
        {
            DatabaseBatch batch = connection.CreateBatch();
            batch.Add("INSERT INTO t VALUES (?)").Add(1);
            batch.Add("INSERT INTO t VALUES (?)").Add(2);
            DatabaseConnectionException closed = await Assert.ThrowsAsync<DatabaseConnectionException>(() =>
                batch.ExecuteAsync().AsTask()
            );
            Assert.Equal(1153, Assert.IsType<DatabaseServerException>(closed.InnerException).ErrorNumber);
            Assert.True(connection.IsBroken);
        }
    }

    private static MySqlConnection Connection(byte[] script, List<byte[]> writes, int maxAutoPrepare = 64)
    {
        var options = new MySqlSourceOptions
        {
            Server = "localhost",
            UserId = "u",
            SslMode = MySqlSslMode.None,
            MaxAutoPrepare = maxAutoPrepare,
            // The COM_QUIT of the dispose is left out.
            WriteObserver = bytes =>
            {
                if (bytes.Length != 5 || bytes.Span[4] != 0x01)
                {
                    writes.Add(bytes.ToArray());
                }
            },
        };
        return MySqlConnection.ForStream(new MySqlScriptedStream(script), options);
    }

    // The scripted packets, then a server that stays connected and sends nothing more.
    private sealed class SilentAfterScript(byte[] script) : Stream
    {
        private readonly MySqlScriptedStream _script = new(script);

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            int read = await _script.ReadAsync(buffer, cancellationToken);
            if (read == 0)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            return read;
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            _script.WriteAsync(buffer, cancellationToken);

        public override void Write(byte[] buffer, int offset, int count) => _script.Write(buffer, offset, count);

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();
    }

    private static MySqlSourceOptions ServerOptions(int port) =>
        new()
        {
            Server = "127.0.0.1",
            Port = port,
            UserId = "u",
            Password = "p",
            SslMode = MySqlSslMode.None,
            Pooling = false,
        };

    private static byte[] PreparePayload(uint statementId, int columns, int parameters) =>
        Join([0], UInt32(statementId), UInt16((ushort)columns), UInt16((ushort)parameters), [0], UInt16(0));

    // The answer to COM_STMT_PREPARE: PREPARE_OK, then a definition per parameter and per column.
    private static byte[] PrepareAnswer(uint statementId, byte[][]? columns = null, int parameters = 0)
    {
        columns ??= [];
        var parts = new List<byte[]> { Packet(1, PreparePayload(statementId, columns.Length, parameters)) };
        byte sequence = 2;
        for (int i = 0; i < parameters; i++)
        {
            parts.Add(Packet(sequence++, Column("?", VarString)));
        }

        foreach (byte[] column in columns)
        {
            parts.Add(Packet(sequence++, column));
        }

        return Join([.. parts]);
    }

    private static byte[] OkAnswer(ulong affected = 0, ushort status = Autocommit) =>
        Packet(1, [0], LengthEncoded(affected), [0], UInt16(status), [0, 0]);

    // The wrap's SET autocommit=0 and START TRANSACTION.
    private static byte[] PrefixAnswers() => Join(OkAnswer(0, 0), OkAnswer(0, InTransaction));

    private static byte[] CommitAnswers() => Join(OkAnswer(0, 0), OkAnswer(0, 0), OkAnswer(0, Autocommit));

    private static byte[] RollbackAnswers() => Join(OkAnswer(0, 0), OkAnswer(0, Autocommit));

    // The DO 0 ahead of a rolling-back write after an error no answer settled.
    private static byte[] ProbeAnswer(ushort status) => OkAnswer(0, status);

    private static byte[] Err(int error) => Packet(1, [0xFF], UInt16((ushort)error), "#HY000"u8.ToArray(), "refused"u8.ToArray());

    private static byte[] EndOfRows(ushort status) => [0xFE, 0, 0, (byte)status, (byte)(status >> 8), 0, 0];

    // A binary result set: the column count, the definitions, the rows and the OK ending them.
    private static byte[] BinaryRows(byte[][] columns, byte[][] rows)
    {
        var parts = new List<byte[]> { Packet(1, LengthEncoded((ulong)columns.Length)) };
        byte sequence = 2;
        foreach (byte[] column in columns)
        {
            parts.Add(Packet(sequence++, column));
        }

        foreach (byte[] row in rows)
        {
            parts.Add(Packet(sequence++, row));
        }

        parts.Add(Packet(sequence, EndOfRows(InTransaction)));
        return Join([.. parts]);
    }

    // A one-column binary row holding a LONG.
    private static byte[] BinaryLong(int value) => Join([0, 0], UInt32((uint)value));

    private static byte[] Column(string name, byte type) =>
        Join(
            LengthEncoded("def"),
            LengthEncoded("darkraise_test"),
            LengthEncoded("t"),
            LengthEncoded("t"),
            LengthEncoded(name),
            LengthEncoded(name),
            [0x0C],
            UInt16(type == Long ? BinaryCharset : (ushort)255),
            UInt32(11),
            [type],
            UInt16(0),
            [0, 0, 0]
        );

    // The command byte of each packet in one write.
    private static byte[] Commands(byte[] write) => [.. Payloads(write).Select(p => p[0])];

    // The text of each COM_QUERY in one write.
    private static string[] Queries(byte[] write) =>
        [.. Payloads(write).Where(p => p[0] == ComQuery).Select(p => Encoding.UTF8.GetString(p.AsSpan(1)))];

    private static uint ExecutedStatement(byte[] payload) => BitConverter.ToUInt32(payload, 1);

    private static List<byte[]> Payloads(byte[] written)
    {
        var payloads = new List<byte[]>();
        int position = 0;
        while (position < written.Length)
        {
            int length = written[position] | (written[position + 1] << 8) | (written[position + 2] << 16);
            payloads.Add(written[(position + 4)..(position + 4 + length)]);
            position += 4 + length;
        }

        return payloads;
    }
}
