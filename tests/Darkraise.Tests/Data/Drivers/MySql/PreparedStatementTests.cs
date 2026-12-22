using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;
using Xunit;
using static Darkraise.Tests.Data.Drivers.MySql.MySqlScriptedStream;

namespace Darkraise.Tests.Data.Drivers.MySql;

public sealed class PreparedStatementTests
{
    private const byte ComQuery = 0x03;
    private const byte ComStmtPrepare = 0x16;
    private const byte ComStmtExecute = 0x17;
    private const byte ComStmtClose = 0x19;
    private const byte Long = 3;
    private const ushort BinaryCharset = 63;

    // SERVER_STATUS_IN_TRANS | SERVER_STATUS_AUTOCOMMIT: the server says a transaction is open, the driver opened none.
    private const ushort InTransaction = 0x0003;

    [Fact]
    public async Task Cached_statement_executes_alone()
    {
        var writes = new List<byte[]>();
        byte[] script = Join(
            PrepareAnswer(1),
            OkAnswer(),
            OkAnswer(),
            PrepareAnswer(2),
            OkAnswer(),
            PrepareAnswer(3),
            OkAnswer(),
            OkAnswer()
        );
        await using (var connection = Connection(script, writes, maxAutoPrepare: 2))
        {
            await connection.CreateCommand("DO 1").ExecuteAsync();
            await connection.CreateCommand("DO 1").ExecuteAsync();
            await connection.CreateCommand("DO 2").ExecuteAsync();
            await connection.CreateCommand("DO 3").ExecuteAsync();
            await connection.CreateCommand("DO 3").ExecuteAsync();
        }

        Assert.Equal(
            [
                [ComStmtPrepare],
                [ComStmtExecute],
            ],
            Commands(writes[0..2])
        );
        Assert.Equal([ComStmtExecute], Commands(writes[2]));
        Assert.Equal(
            [
                [ComStmtPrepare],
                [ComStmtExecute],
            ],
            Commands(writes[3..5])
        );
        // DO 3 evicts DO 1, the least recently used: its close leads the next write.
        Assert.Equal(
            [
                [ComStmtPrepare],
                [ComStmtClose, ComStmtExecute],
            ],
            Commands(writes[5..7])
        );
        Assert.Equal(1u, ClosedStatement(writes[6]));
        Assert.Equal([ComStmtExecute], Commands(writes[7]));

        writes.Clear();
        byte[] uncached = Join(PrepareAnswer(1), OkAnswer(), PrepareAnswer(2), OkAnswer(), OkAnswer());
        await using (var connection = Connection(uncached, writes, maxAutoPrepare: 0))
        {
            await connection.CreateCommand("DO 1").ExecuteAsync();
            await connection.CreateCommand("DO 1").ExecuteAsync();
            await connection.QueryTextAsync("DO 0", CancellationToken.None);
        }

        Assert.Equal(
            [
                [ComStmtPrepare],
                [ComStmtExecute],
                [ComStmtClose, ComStmtPrepare],
                [ComStmtExecute],
            ],
            Commands(writes[0..4])
        );
        Assert.Equal(1u, ClosedStatement(writes[2]));
        Assert.Equal([ComStmtClose, ComQuery], Commands(writes[4]));
        Assert.Equal(2u, ClosedStatement(writes[4]));
    }

    [Theory]
    [InlineData(1243, (ushort)2)]
    [InlineData(1615, (ushort)2)]
    [InlineData(1243, InTransaction)]
    public async Task Unknown_handler_reruns_once_outside_transactions(int error, ushort status)
    {
        var writes = new List<byte[]>();
        byte[] script = Join(PrepareAnswer(1), OkAnswer(status: status), Err(error), PrepareAnswer(2), OkAnswer(affected: 3));
        await using (var connection = Connection(script, writes))
        {
            await connection.CreateCommand("DO 1").ExecuteAsync();
            Assert.Equal(3, await connection.CreateCommand("DO 1").ExecuteAsync());
        }

        Assert.Equal([ComStmtExecute], Commands(writes[2]));
        byte[] reprepare = Commands(writes[3]);
        Assert.Equal(ComStmtPrepare, reprepare[^1]);
        Assert.Equal(error == 1615 ? [ComStmtClose, ComStmtPrepare] : [ComStmtPrepare], reprepare);
        Assert.Equal([ComStmtExecute], Commands(writes[4]));

        writes.Clear();
        byte[] twice = Join(PrepareAnswer(1), OkAnswer(status: status), Err(1243), PrepareAnswer(2), Err(1243));
        await using (var connection = Connection(twice, writes))
        {
            await connection.CreateCommand("DO 1").ExecuteAsync();
            DatabaseServerException surfaced = await Assert.ThrowsAsync<DatabaseServerException>(() =>
                connection.CreateCommand("DO 1").ExecuteAsync().AsTask()
            );
            Assert.Equal(1243, surfaced.ErrorNumber);
            Assert.False(connection.IsBroken);
        }

        Assert.Equal(5, writes.Count);
    }

    // A procedure raises either error itself after a part of it committed, so the driver leaves the call to the caller.
    [Theory]
    [InlineData(1243)]
    [InlineData(1615)]
    public async Task A_statement_that_may_commit_unseen_never_reruns(int error)
    {
        var writes = new List<byte[]>();
        byte[] script = Join(PrepareAnswer(1), OkAnswer(), Err(error), PrepareAnswer(2), OkAnswer(), Err(1213), Err(1213));
        await using MySqlConnection connection = Connection(script, writes);
        await connection.CreateCommand("CALL p()").ExecuteAsync();

        DatabaseServerException surfaced = await Failure(connection, mark: true);
        Assert.Equal((error, true, false), (surfaced.ErrorNumber, surfaced.OutcomeUnknown, surfaced.IsTransient));
        Assert.Equal(3, writes.Count);

        // The statement left the cache, and the mark is the command's own.
        await connection.CreateCommand("CALL p()").ExecuteAsync();
        DatabaseServerException marked = await Failure(connection, mark: true);
        Assert.Equal((1213, true, false), (marked.ErrorNumber, marked.OutcomeUnknown, marked.IsTransient));
        DatabaseServerException plain = await Failure(connection, mark: false);
        Assert.Equal((1213, false, true), (plain.ErrorNumber, plain.OutcomeUnknown, plain.IsTransient));
        Assert.False(connection.IsBroken);

        static Task<DatabaseServerException> Failure(MySqlConnection connection, bool mark)
        {
            DatabaseCommand command = connection.CreateCommand("CALL p()");
            if (mark)
                command.MayCommitUnseen();
            return Assert.ThrowsAsync<DatabaseServerException>(() => command.ExecuteAsync().AsTask());
        }
    }

    // A refused COM_STMT_PREPARE ran nothing.
    [Fact]
    public async Task A_refused_prepare_keeps_its_outcome()
    {
        await using MySqlConnection connection = Connection(Err(1305), []);
        DatabaseCommand command = connection.CreateCommand("CALL missing()");
        command.MayCommitUnseen();

        DatabaseServerException refused = await Assert.ThrowsAsync<DatabaseServerException>(() =>
            command.ExecuteAsync().AsTask()
        );

        Assert.Equal((1305, false), (refused.ErrorNumber, refused.OutcomeUnknown));
    }

    [Fact]
    public async Task Prepared_count_cap_halves_the_cache()
    {
        var writes = new List<byte[]>();
        byte[] script = Join(
            PrepareAnswer(1),
            OkAnswer(),
            PrepareAnswer(2),
            OkAnswer(),
            PrepareAnswer(3),
            OkAnswer(),
            PrepareAnswer(4),
            OkAnswer(),
            Err(1461),
            PrepareAnswer(5),
            OkAnswer(),
            OkAnswer(),
            OkAnswer()
        );
        await using (var connection = Connection(script, writes, maxAutoPrepare: 8))
        {
            for (int i = 1; i <= 5; i++)
            {
                await connection.CreateCommand($"DO {i}").ExecuteAsync();
            }

            // DO 3 and DO 4 stayed cached; DO 1 and DO 2 went with the older half.
            await connection.CreateCommand("DO 3").ExecuteAsync();
            await connection.CreateCommand("DO 4").ExecuteAsync();
        }

        Assert.Equal([ComStmtPrepare], Commands(writes[8]));
        Assert.Equal([ComStmtClose, ComStmtClose, ComStmtPrepare], Commands(writes[9]));
        List<byte[]> retry = Payloads(writes[9]);
        Assert.Equal([1u, 2u], [BitConverter.ToUInt32(retry[0], 1), BitConverter.ToUInt32(retry[1], 1)]);
        Assert.Equal("DO 5", Encoding.UTF8.GetString(retry[2], 1, retry[2].Length - 1));
        Assert.Equal([ComStmtExecute], Commands(writes[10]));
        Assert.Equal([ComStmtExecute], Commands(writes[11]));
        Assert.Equal([ComStmtExecute], Commands(writes[12]));

        byte[] again = Join(Err(1461), Err(1461));
        await using (var connection = Connection(again, []))
        {
            DatabaseServerException surfaced = await Assert.ThrowsAsync<DatabaseServerException>(() =>
                connection.CreateCommand("DO 1").ExecuteAsync().AsTask()
            );
            Assert.Equal(1461, surfaced.ErrorNumber);
        }
    }

    [Fact]
    public async Task Refused_statement_goes_through_com_query()
    {
        var writes = new List<byte[]>();
        byte[] script = Join(Err(1295), OkAnswer(), OkAnswer(), Err(1295));
        await using (var connection = Connection(script, writes))
        {
            await connection.CreateCommand("SAVEPOINT a").ExecuteAsync();
            await connection.CreateCommand("SAVEPOINT a").ExecuteAsync();

            DatabaseCommand parameterized = connection.CreateCommand("SAVEPOINT b");
            parameterized.Parameters.Add(1);
            DatabaseServerException refused = await Assert.ThrowsAsync<DatabaseServerException>(() =>
                parameterized.ExecuteAsync().AsTask()
            );
            Assert.Equal(1295, refused.ErrorNumber);
            Assert.False(connection.IsBroken);
        }

        Assert.Equal(
            [
                [ComStmtPrepare],
                [ComQuery],
                [ComQuery],
                [ComStmtPrepare],
            ],
            Commands(writes)
        );
        Assert.Equal("SAVEPOINT a", Encoding.UTF8.GetString(writes[2], 5, writes[2].Length - 5));
    }

    [Fact]
    public async Task Column_definitions_are_reparsed_only_when_changed()
    {
        byte[][] columns = [Column("a", Long)];
        byte[][] changed = [Column("b", Long)];
        byte[] script = Join(PrepareAnswer(1, columns), Rows(columns), Rows(columns), Rows(changed));
        await using var connection = Connection(script, []);

        Assert.Equal("a", await FirstName(connection));
        Assert.Equal(1, connection.Statements.Find("SELECT a")!.ColumnParses);
        Assert.Equal("a", await FirstName(connection));
        Assert.Equal(1, connection.Statements.Find("SELECT a")!.ColumnParses);
        Assert.Equal("b", await FirstName(connection));
        Assert.Equal(2, connection.Statements.Find("SELECT a")!.ColumnParses);

        static async Task<string> FirstName(MySqlConnection connection)
        {
            await using RowReader reader = await connection.CreateCommand("SELECT a").ExecuteReaderAsync();
            return reader.GetFieldName(0);
        }
    }

    [Fact]
    public async Task Parameter_count_mismatch_throws_before_execute()
    {
        var writes = new List<byte[]>();
        await using (var connection = Connection(PrepareAnswer(1, [], parameters: 2), writes))
        {
            DatabaseCommand command = connection.CreateCommand("DO ? + ?");
            command.Parameters.Add(1);
            await Assert.ThrowsAsync<ArgumentException>(() => command.ExecuteAsync().AsTask());
            Assert.False(connection.IsBroken);

            command = connection.CreateCommand("DO ? + ?");
            command.Parameters.Add(1);
            await Assert.ThrowsAsync<ArgumentException>(() => command.ExecuteAsync().AsTask());
        }

        Assert.Equal(
            [
                [ComStmtPrepare],
            ],
            Commands(writes)
        );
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

    // The answer to COM_STMT_PREPARE: PREPARE_OK, then a definition per parameter and per column.
    private static byte[] PrepareAnswer(uint statementId, byte[][]? columns = null, int parameters = 0)
    {
        columns ??= [];
        var parts = new List<byte[]>
        {
            Packet(1, [0], UInt32(statementId), UInt16((ushort)columns.Length), UInt16((ushort)parameters), [0], UInt16(0)),
        };
        byte sequence = 2;
        for (int i = 0; i < parameters; i++)
        {
            parts.Add(Packet(sequence++, Column("?", 253)));
        }

        foreach (byte[] column in columns)
        {
            parts.Add(Packet(sequence++, column));
        }

        return Join([.. parts]);
    }

    private static byte[] OkAnswer(ulong affected = 0, ushort status = 2) =>
        Packet(1, [0], LengthEncoded(affected), [0], UInt16(status), [0, 0]);

    private static byte[] Err(int error) => Packet(1, [0xFF], UInt16((ushort)error), "#HY000"u8.ToArray(), "refused"u8.ToArray());

    // A result set with no rows: the column count, the definitions and the OK ending them.
    private static byte[] Rows(byte[][] columns)
    {
        var parts = new List<byte[]> { Packet(1, LengthEncoded((ulong)columns.Length)) };
        byte sequence = 2;
        foreach (byte[] column in columns)
        {
            parts.Add(Packet(sequence++, column));
        }

        parts.Add(Packet(sequence, [0xFE, 0, 0, 0x02, 0, 0, 0]));
        return Join([.. parts]);
    }

    private static byte[] Column(string name, byte type) =>
        Join(
            LengthEncoded("def"),
            LengthEncoded("darkraise_test"),
            LengthEncoded("t"),
            LengthEncoded("t"),
            LengthEncoded(name),
            LengthEncoded(name),
            [0x0C],
            UInt16(BinaryCharset),
            UInt32(11),
            [type],
            UInt16(0),
            [0],
            [0, 0]
        );

    private static byte[][] Commands(List<byte[]> writes) => [.. writes.Select(Commands)];

    // The command byte of each packet in one write.
    private static byte[] Commands(byte[] write) => [.. Payloads(write).Select(p => p[0])];

    private static uint ClosedStatement(byte[] write) => BitConverter.ToUInt32(Payloads(write)[0], 1);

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
