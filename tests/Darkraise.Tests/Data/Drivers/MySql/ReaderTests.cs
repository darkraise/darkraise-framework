using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;
using Darkraise.Data.Drivers.MySql.Protocol;
using Xunit;
using static Darkraise.Tests.Data.Drivers.MySql.MySqlScriptedStream;

namespace Darkraise.Tests.Data.Drivers.MySql;

public sealed class ReaderTests
{
    private const byte Long = 3;
    private const byte LongLong = 8;
    private const byte VarString = 253;
    private const ushort Utf8mb4 = 255;
    private const ushort BinaryCharset = 63;

    [Fact]
    public async Task Decodes_binary_rows()
    {
        byte[][] columns = [Column("a", Long), Column("b", LongLong), Column("c", VarString, Utf8mb4)];
        byte[] script = Join(
            PrepareAnswer(statementId: 1, columns),
            ExecuteHeader(columns),
            Packet(5, BinaryRow(3, null, Int32(7), Int64(9_000_000_000), LengthEncoded("é"))),
            Packet(6, BinaryRow(3, null, Int32(8), Int64(1), LengthEncoded("x"))),
            Packet(7, EndOfRows())
        );
        var stream = new MySqlScriptedStream(script);
        await using var connection = MySqlConnection.ForStream(stream, Options());

        await using (RowReader reader = await connection.CreateCommand("SELECT a, b, c FROM t").ExecuteReaderAsync())
        {
            Assert.Equal(3, reader.FieldCount);
            Assert.Equal("b", reader.GetFieldName(1));
            Assert.Equal(-1, reader.RecordsAffected);
            Assert.True(await reader.ReadAsync());
            Assert.Equal(7, reader.GetInt32(0));
            Assert.Equal(9_000_000_000, reader.GetInt64(1));
            Assert.Equal("é", reader.GetString(2));
            Assert.Equal(7L, reader.GetInt64(0));
            Assert.Equal(-1, reader.RecordsAffected);
            Assert.True(await reader.ReadAsync());
            Assert.Equal(8, reader.GetInt32(0));
            Assert.False(await reader.ReadAsync());
            Assert.False(await reader.NextResultAsync());
        }

        List<byte[]> written = Payloads(stream.Written);
        Assert.Equal([0x16, .. Encoding.UTF8.GetBytes("SELECT a, b, c FROM t")], written[0]);
        // COM_STMT_EXECUTE: statement 1, no cursor, one iteration, no parameters.
        Assert.Equal([0x17, 1, 0, 0, 0, 0, 1, 0, 0, 0], written[1]);
    }

    [Fact]
    public async Task Parameters_are_sent_typed_in_binary()
    {
        byte[][] columns = [Column("x", LongLong)];
        byte[] script = Join(
            PrepareAnswer(statementId: 9, columns, parameters: 4),
            ExecuteHeader(columns),
            Packet(3, EndOfRows())
        );
        var stream = new MySqlScriptedStream(script);
        await using var connection = MySqlConnection.ForStream(stream, Options());
        DatabaseCommand command = connection.CreateCommand("SELECT ?, ?, ?, ?");
        command.Parameters.Add(-2);
        command.Parameters.Add(5L);
        command.Parameters.Add("ü");
        command.Parameters.AddNull(ScalarKind.Int32);

        Assert.Equal(-1, await command.ExecuteAsync());

        byte[] execute = Payloads(stream.Written)[1];
        byte[] expected =
        [
            0x17,
            9,
            0,
            0,
            0,
            0,
            1,
            0,
            0,
            0,
            0b0000_1000, // the null bitmap: the fourth parameter
            1, // new parameters bound
            Long,
            0,
            LongLong,
            0,
            VarString,
            0,
            Long,
            0,
            .. Int32(-2),
            .. Int64(5),
            .. LengthEncoded("ü"),
        ];
        Assert.Equal(expected, execute);
    }

    [Fact]
    public async Task Getter_mismatches_and_nulls_throw()
    {
        byte[][] columns = [Column("a", Long), Column("b", Long), Column("c", Long)];
        byte[] script = Join(
            PrepareAnswer(statementId: 1, columns),
            ExecuteHeader(columns),
            Packet(5, BinaryRow(3, 1, Int32(1), Int32(70_000))),
            Packet(6, EndOfRows())
        );
        await using var connection = MySqlConnection.ForStream(new MySqlScriptedStream(script), Options());
        await using RowReader reader = await connection.CreateCommand("SELECT a, b, c FROM t").ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());

        InvalidCastException mismatch = Assert.Throws<InvalidCastException>(() => reader.GetString(0));
        Assert.Contains("a", mismatch.Message, StringComparison.Ordinal);
        Assert.Contains("INT", mismatch.Message, StringComparison.Ordinal);
        Assert.Contains("GetString", mismatch.Message, StringComparison.Ordinal);
        Assert.True(reader.IsNull(1));
        Assert.Throws<InvalidCastException>(() => reader.GetInt32(1));
        InvalidCastException range = Assert.Throws<InvalidCastException>(() => reader.GetInt16(2));
        Assert.DoesNotContain("70000", range.Message, StringComparison.Ordinal);
        Assert.Equal(70_000, reader.GetInt32(2));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reading_rows_allocates_nothing_per_row(bool text)
    {
        Assert.SkipWhen(
            Postgres.ReaderTests.IsDebugBuild,
            "Per-row allocation is measured in Release: run tools/test.sh --project core -c Release Reading_rows_allocates"
        );
        const int rows = 1000;
        byte[][] columns = [Column("a", Long), Column("b", Long), Column("c", Long)];
        var parts = new List<byte[]> { text ? [] : PrepareAnswer(statementId: 1, columns), ExecuteHeader(columns) };
        for (int i = 0; i < rows; i++)
        {
            byte sequence = (byte)(5 + i);
            parts.Add(
                text
                    ? Packet(sequence, LengthEncoded($"{i}"), LengthEncoded($"{i + 1}"), LengthEncoded($"{i + 2}"))
                    : Packet(sequence, BinaryRow(3, null, Int32(i), Int32(i + 1), Int32(i + 2)))
            );
        }

        parts.Add(Packet(unchecked((byte)(5 + rows)), EndOfRows()));
        MySqlSourceOptions options = Options();
        options.ForceTextProtocolForTest = text;
        await using var connection = MySqlConnection.ForStream(new MySqlScriptedStream(Join([.. parts]), maxRead: 4096), options);
        await using RowReader reader = await connection.CreateCommand("SELECT a, b, c FROM t").ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        long sum = reader.GetInt32(0) + reader.GetInt32(1) + reader.GetInt32(2);

        long before = GC.GetAllocatedBytesForCurrentThread();
        int read = 1;
        while (await reader.ReadAsync())
        {
            sum += reader.GetInt32(0) + reader.GetInt32(1) + reader.GetInt32(2);
            read++;
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(rows, read);
        Assert.Equal(3L * rows * (rows + 1) / 2, sum);
        Assert.Equal(0, allocated);
    }

    [Fact]
    public async Task Strings_are_strict_and_local_infile_breaks()
    {
        int writes = 0;
        MySqlSourceOptions options = Options();
        options.WriteObserver = _ => writes++;
        await using (var quiet = MySqlConnection.ForStream(new MySqlScriptedStream([]), options))
        {
            DatabaseCommand command = quiet.CreateCommand("SELECT ?");
            Assert.Throws<ArgumentException>(() => command.Parameters.Add("a\uD800b"));
            Assert.Equal(0, writes);
        }

        byte[][] columns = [Column("c", VarString, Utf8mb4)];
        byte[] invalid = Join(
            PrepareAnswer(statementId: 1, columns),
            ExecuteHeader(columns),
            Packet(3, BinaryRow(1, null, [2, 0xC3, 0x28])),
            Packet(4, EndOfRows())
        );
        await using (var connection = MySqlConnection.ForStream(new MySqlScriptedStream(invalid), Options()))
        {
            await using RowReader reader = await connection.CreateCommand("SELECT c FROM t").ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Throws<DatabaseProtocolException>(() => reader.GetString(0));
        }

        byte[] infile = Join(PrepareAnswer(statementId: 1, []), Packet(1, [0xFB, .. "data.csv"u8]));
        await using (var connection = MySqlConnection.ForStream(new MySqlScriptedStream(infile), Options()))
        {
            await Assert.ThrowsAsync<DatabaseProtocolException>(() =>
                connection.CreateCommand("LOAD DATA LOCAL INFILE 'data.csv' INTO TABLE t").ExecuteAsync().AsTask()
            );
            Assert.True(connection.IsBroken);
            await Assert.ThrowsAsync<DatabaseConnectionException>(() =>
                connection.CreateCommand("SELECT 1").ExecuteAsync().AsTask()
            );
        }
    }

    [Fact]
    public async Task Starting_a_command_while_a_reader_is_open_throws()
    {
        byte[][] columns = [Column("a", Long)];
        byte[] script = Join(
            PrepareAnswer(statementId: 1, columns),
            ExecuteHeader(columns),
            Packet(3, BinaryRow(1, null, Int32(1))),
            Packet(4, EndOfRows())
        );
        await using var connection = MySqlConnection.ForStream(new MySqlScriptedStream(script), Options());
        await using RowReader reader = await connection.CreateCommand("SELECT a FROM t").ExecuteReaderAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            connection.CreateCommand("SELECT 2").ExecuteReaderAsync().AsTask()
        );
    }

    [Fact]
    public async Task Decodes_the_bench_columns_in_binary()
    {
        const int rows = 1000;
        var guid = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
        byte[][] columns =
        [
            Column("is_active", ColumnTypes.Tiny),
            Column("balance", ColumnTypes.NewDecimal),
            Column("score", ColumnTypes.Double),
            Column("created", ColumnTypes.DateTime),
            Column("external_id", ColumnTypes.String, Utf8mb4),
        ];
        byte[] created = Join([11], UInt16(2026), [12, 9, 10, 11, 12], UInt32(345678));
        byte[] row = BinaryRow(
            5,
            null,
            [1],
            LengthEncoded("1234.50"),
            BitConverter.GetBytes(0.25),
            created,
            LengthEncoded(guid.ToString("D"))
        );
        var parts = new List<byte[]> { PrepareAnswer(statementId: 1, columns), ExecuteHeader(columns) };
        for (int i = 0; i < rows; i++)
        {
            parts.Add(Packet(unchecked((byte)(7 + i)), row));
        }

        parts.Add(Packet(unchecked((byte)(7 + rows)), EndOfRows()));
        await using var connection = MySqlConnection.ForStream(
            new MySqlScriptedStream(Join([.. parts]), maxRead: 4096),
            Options()
        );
        await using RowReader reader = await connection.CreateCommand("SELECT * FROM bench").ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.True(reader.GetBoolean(0));
        Assert.Equal(1234.50m, reader.GetDecimal(1));
        Assert.Equal(0.25, reader.GetDouble(2));
        DateTime expected = new DateTime(2026, 12, 9, 10, 11, 12, DateTimeKind.Unspecified).AddTicks(3_456_780);
        Assert.Equal(expected, reader.GetDateTime(3));
        Assert.Equal(DateTimeKind.Unspecified, reader.GetDateTime(3).Kind);
        Assert.Equal(guid, reader.GetGuid(4));

        long before = GC.GetAllocatedBytesForCurrentThread();
        int read = 1;
        decimal sum = 0;
        while (await reader.ReadAsync())
        {
            sum += reader.GetBoolean(0) ? 1 : 0;
            sum += reader.GetDecimal(1) + (decimal)reader.GetDouble(2) + reader.GetDateTime(3).Second;
            sum += reader.GetGuid(4) == guid ? 1 : 0;
            read++;
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(rows, read);
        Assert.Equal((rows - 1) * (1 + 1234.50m + 0.25m + 12 + 1), sum);
        // Per-row allocation is measured in Release only, as Reading_rows_allocates_nothing_per_row is.
        if (!Postgres.ReaderTests.IsDebugBuild)
        {
            Assert.Equal(0, allocated);
        }

        byte[][] dateOnly = [Column("created", ColumnTypes.DateTime)];
        byte[] malformed = Join(
            PrepareAnswer(statementId: 1, dateOnly),
            ExecuteHeader(dateOnly),
            Packet(3, BinaryRow(1, null, [5, 0xEA, 0x07, 12, 9, 10])),
            Packet(4, EndOfRows())
        );
        await using var broken = MySqlConnection.ForStream(new MySqlScriptedStream(malformed), Options());
        await using RowReader five = await broken.CreateCommand("SELECT created FROM bench").ExecuteReaderAsync();
        Assert.True(await five.ReadAsync());
        Assert.Throws<DatabaseProtocolException>(() => five.GetDateTime(0));
    }

    private static MySqlSourceOptions Options() =>
        new()
        {
            Server = "localhost",
            UserId = "u",
            SslMode = MySqlSslMode.None,
        };

    // The answer to COM_STMT_PREPARE: PREPARE_OK, then a definition per parameter and per column.
    private static byte[] PrepareAnswer(uint statementId, byte[][] columns, int parameters = 0)
    {
        var parts = new List<byte[]>
        {
            Packet(1, [0], UInt32(statementId), UInt16((ushort)columns.Length), UInt16((ushort)parameters), [0], UInt16(0)),
        };
        byte sequence = 2;
        for (int i = 0; i < parameters; i++)
        {
            parts.Add(Packet(sequence++, Column("?", 253, BinaryCharset)));
        }

        foreach (byte[] column in columns)
        {
            parts.Add(Packet(sequence++, column));
        }

        return Join([.. parts]);
    }

    // A result set's column count and definitions; its first row is sequence id 2 + the column count.
    private static byte[] ExecuteHeader(byte[][] columns)
    {
        var parts = new List<byte[]> { Packet(1, LengthEncoded((ulong)columns.Length)) };
        byte sequence = 2;
        foreach (byte[] column in columns)
        {
            parts.Add(Packet(sequence++, column));
        }

        return Join([.. parts]);
    }

    private static byte[] Column(string name, byte type, ushort charset = BinaryCharset) =>
        Join(
            LengthEncoded("def"),
            LengthEncoded("darkraise_test"),
            LengthEncoded("t"),
            LengthEncoded("t"),
            LengthEncoded(name),
            LengthEncoded(name),
            [0x0C],
            UInt16(charset),
            UInt32(11),
            [type],
            UInt16(0),
            [0],
            [0, 0]
        );

    // A binary row: header 0x00, the null bitmap (offset 2), the non-null values.
    private static byte[] BinaryRow(int columns, int? nullColumn, params byte[][] values)
    {
        byte[] bitmap = new byte[(columns + 9) / 8];
        if (nullColumn is int index)
        {
            bitmap[(index + 2) / 8] |= (byte)(1 << ((index + 2) % 8));
        }

        return Join([0], bitmap, Join(values));
    }

    private static byte[] EndOfRows() => [0xFE, 0, 0, 0x22, 0, 0, 0];

    private static byte[] Int32(int value) => BitConverter.GetBytes(value);

    private static byte[] Int64(long value) => BitConverter.GetBytes(value);

    // The payloads of the packets written, in order.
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
