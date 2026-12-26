using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;
using Xunit;
using static Darkraise.Tests.Data.Drivers.MySql.MySqlScriptedStream;

namespace Darkraise.Tests.Data.Drivers.MySql;

public sealed class ScriptTests
{
    private const byte ComQuery = 0x03;
    private const byte ComStmtPrepare = 0x16;
    private const byte ComStmtExecute = 0x17;
    private const byte ComSetOption = 0x1B;
    private const byte Long = 3;
    private const ushort BinaryCharset = 63;
    private const ushort InTransaction = 0x0001;
    private const ushort Autocommit = 0x0002;
    private const ushort MoreResults = 0x0008;
    private const ushort PsOutParams = 0x1000;

    [Fact]
    public async Task Script_toggles_multi_statements()
    {
        var writes = new List<byte[]>();
        byte[] script = Join(
            PrefixAnswers(),
            SetOptionAnswer(),
            Packet(1, Ok(2, InTransaction | MoreResults)),
            Packet(2, Ok(3, InTransaction)),
            SetOptionAnswer(),
            CommitAnswers()
        );
        const string Sql = "INSERT INTO a VALUES (1), (2); UPDATE b SET n = 1";
        await using (MySqlConnection connection = Connection(script, writes))
        {
            Assert.Equal(5, await connection.ExecuteScriptAsync(Sql, CancellationToken.None));
            Assert.False(connection.IsBroken);
        }

        Assert.Equal(2, writes.Count);
        Assert.Equal([ComQuery, ComQuery, ComSetOption, ComQuery, ComSetOption], Commands(writes[0]));
        Assert.Equal(["SET autocommit=0", "START TRANSACTION", Sql], Queries(writes[0]));
        List<byte[]> payloads = Payloads(writes[0]);
        Assert.Equal([ComSetOption, 0, 0], payloads[2]);
        Assert.Equal([ComSetOption, 1, 0], payloads[4]);
        Assert.Equal(["COMMIT", "ROLLBACK", "SET autocommit=1"], Queries(writes[1]));
    }

    // The third row: an error that rolled the wrap's transaction back (a deadlock) leaves the answer to COM_SET_OPTION
    // without SERVER_STATUS_IN_TRANS, which is no implicit commit. Unless an OK already showed an implicit commit, a DO 0
    // leads the rolling-back write: its answer without SERVER_STATUS_IN_TRANS (the fourth row) is a DDL statement that
    // committed before it failed, or the error's own rollback.
    [Theory]
    [InlineData(InTransaction, InTransaction, InTransaction, false)]
    [InlineData(Autocommit, InTransaction, (ushort)0, true)]
    [InlineData(InTransaction, Autocommit, InTransaction, false)]
    [InlineData(InTransaction, InTransaction, Autocommit, true)]
    public async Task Failed_script_rolls_back(ushort firstStatus, ushort afterStatus, ushort probeStatus, bool committedBefore)
    {
        var writes = new List<byte[]>();
        byte[] script = Join(
            PrefixAnswers(),
            SetOptionAnswer(),
            Packet(1, Ok(1, (ushort)(firstStatus | MoreResults))),
            Packet(2, [0xFF], UInt16(1062), "#23000"u8.ToArray(), "Duplicate entry"u8.ToArray()),
            SetOptionAnswer(afterStatus),
            probeStatus == 0 ? [] : OkAnswer(probeStatus),
            RollbackAnswers()
        );
        await using MySqlConnection connection = Connection(script, writes);
        DatabaseServerException error = await Assert.ThrowsAsync<DatabaseServerException>(() =>
            connection.ExecuteScriptAsync("INSERT INTO a VALUES (1); INSERT INTO a VALUES (1)", CancellationToken.None).AsTask()
        );

        Assert.Equal(1062, error.ErrorNumber);
        Assert.Null(error.StatementIndex);
        Assert.Equal(committedBefore, error.OutcomeUnknown);
        Assert.False(committedBefore && error.IsTransient);
        Assert.False(connection.IsBroken);
        Assert.Equal(2, writes.Count);
        Assert.Equal(
            probeStatus == 0 ? ["ROLLBACK", "SET autocommit=1"] : ["DO 0", "ROLLBACK", "SET autocommit=1"],
            Queries(writes[1])
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_script_that_may_commit_unseen_is_not_transient(bool unseen)
    {
        byte[] script = Join(
            PrefixAnswers(),
            SetOptionAnswer(),
            Packet(1, [0xFF], UInt16(1213), "#40001"u8.ToArray(), "Deadlock found"u8.ToArray()),
            SetOptionAnswer(InTransaction),
            OkAnswer(InTransaction),
            RollbackAnswers()
        );
        await using MySqlConnection connection = Connection(script, []);

        DatabaseServerException error = await Assert.ThrowsAsync<DatabaseServerException>(() =>
            connection.ExecuteScriptAsync("CALL p()", unseen, CancellationToken.None).AsTask()
        );

        Assert.Equal((1213, unseen, !unseen), (error.ErrorNumber, error.OutcomeUnknown, error.IsTransient));
    }

    [Fact]
    public async Task Call_results_and_out_parameters()
    {
        var writes = new List<byte[]>();
        byte[] call = Join(
            ResultSet(1, Column("a", Long), BinaryLong(1), (ushort)(Autocommit | MoreResults)),
            ResultSet(5, Column("o", Long), BinaryLong(2), (ushort)(Autocommit | MoreResults | PsOutParams)),
            Packet(9, Ok(3, Autocommit))
        );
        byte[] script = Join(PrepareAnswer(1), call, call);
        await using (MySqlConnection connection = Connection(script, writes))
        {
            DatabaseCommand command = connection.CreateCommand("CALL p()");
            var values = new List<int>();
            await using (RowReader reader = await command.ExecuteReaderAsync())
            {
                Assert.True(await reader.ReadAsync());
                values.Add(reader.GetInt32(0));
                Assert.False(await reader.ReadAsync());
                Assert.Equal(-1, reader.RecordsAffected);

                Assert.True(await reader.NextResultAsync());
                Assert.Equal("o", reader.GetFieldName(0));
                Assert.True(await reader.ReadAsync());
                values.Add(reader.GetInt32(0));
                Assert.False(await reader.ReadAsync());

                // The trailing OK is not a result: it supplies the statement's count.
                Assert.False(await reader.NextResultAsync());
                Assert.Equal(3, reader.RecordsAffected);
                Assert.False(await reader.NextResultAsync());
            }

            Assert.Equal([1, 2], values);
            Assert.Equal(3, await command.ExecuteAsync());
            Assert.False(connection.IsBroken);
        }

        Assert.Equal([ComStmtPrepare], Commands(writes[0]));
        Assert.Equal([ComStmtExecute], Commands(writes[1]));
        Assert.Equal([ComStmtExecute], Commands(writes[2]));
    }

    [Fact]
    public async Task Last_insert_id_comes_from_each_ok_packet()
    {
        var writes = new List<byte[]>();
        byte[] script = Join(
            PrepareAnswer(1),
            PrepareAnswer(2),
            PrefixAnswers(),
            Packet(1, Ok(1, InTransaction, lastInsertId: 41)),
            Packet(1, Ok(1, InTransaction, lastInsertId: 42)),
            CommitAnswers(),
            PrepareAnswer(3),
            Packet(1, Ok(1, Autocommit, lastInsertId: (ulong)long.MaxValue + 1))
        );
        await using MySqlConnection connection = Connection(script, writes);
        DatabaseBatch batch = connection.CreateBatch();
        batch.Add("INSERT INTO a () VALUES ()");
        batch.Add("INSERT INTO b () VALUES ()");
        var ids = new List<long>();
        await using (RowReader reader = await batch.ExecuteReaderAsync())
        {
            do
            {
                ids.Add(reader.LastInsertId);
            } while (await reader.NextResultAsync());
        }

        Assert.Equal([41L, 42L], ids);

        await using RowReader large = await connection.CreateCommand("INSERT INTO c () VALUES ()").ExecuteReaderAsync();
        InvalidCastException error = Assert.Throws<InvalidCastException>(() => large.LastInsertId);
        Assert.Contains("LastInsertId", error.Message, StringComparison.Ordinal);
    }

    private static MySqlConnection Connection(byte[] script, List<byte[]> writes)
    {
        var options = new MySqlSourceOptions
        {
            Server = "localhost",
            UserId = "u",
            SslMode = MySqlSslMode.None,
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

    private static byte[] Ok(ulong affected, ushort status, ulong lastInsertId = 0) =>
        Join([0], LengthEncoded(affected), LengthEncoded(lastInsertId), UInt16(status), [0, 0]);

    private static byte[] OkAnswer(ushort status) => Packet(1, Ok(0, status));

    // The wrap's SET autocommit=0 and START TRANSACTION.
    private static byte[] PrefixAnswers() => Join(OkAnswer(0), OkAnswer(InTransaction));

    private static byte[] CommitAnswers() => Join(OkAnswer(0), OkAnswer(0), OkAnswer(Autocommit));

    private static byte[] RollbackAnswers() => Join(OkAnswer(0), OkAnswer(Autocommit));

    // COM_SET_OPTION answers with an OK packet whose header is 0xFE under CLIENT_DEPRECATE_EOF.
    private static byte[] SetOptionAnswer(ushort status = InTransaction) => Packet(1, [0xFE, 0, 0], UInt16(status), [0, 0]);

    private static byte[] PrepareAnswer(uint statementId) =>
        Packet(1, Join([0], UInt32(statementId), UInt16(0), UInt16(0), [0], UInt16(0)));

    // A one-column, one-row binary result set whose packets start at the given sequence id.
    private static byte[] ResultSet(byte sequence, byte[] column, byte[] row, ushort endStatus) =>
        Join(
            Packet(sequence, LengthEncoded(1)),
            Packet((byte)(sequence + 1), column),
            Packet((byte)(sequence + 2), row),
            Packet((byte)(sequence + 3), [0xFE, 0, 0], UInt16(endStatus), [0, 0])
        );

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
            UInt16(BinaryCharset),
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
