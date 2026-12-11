using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;
using Darkraise.Data.Drivers.MySql.Protocol;
using Xunit;
using static Darkraise.Tests.Data.Drivers.MySql.MySqlScriptedStream;

namespace Darkraise.Tests.Data.Drivers.MySql;

// The value codecs of spec §3.6 through the parameter writer and the reader: the binary vectors follow the
// COM_STMT_EXECUTE and binary-row layouts of the MySQL protocol documentation, the text vectors the server's text
// formats.
public sealed class CodecTests
{
    private const ushort Utf8mb4 = 255;
    private const ushort BinaryCharset = 63;

    private static readonly Guid SampleGuid = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");

    // One kind's case: the parameter, the type and bytes it is sent as, the column it is read from, its text form,
    // and the getter with the value it must return.
    private sealed record Case(
        Action<DatabaseCommand> Add,
        byte ParameterType,
        byte[] Value,
        byte ColumnType,
        ushort Charset,
        byte[] Text,
        Func<RowReader, object> Read,
        object Expected,
        MySqlGuidFormat GuidFormat = MySqlGuidFormat.Char36
    );

    public static TheoryData<string> Kinds =>
        [
            "Boolean",
            "Int16",
            "Int32",
            "Int64",
            "Single",
            "Double",
            "Decimal",
            "String",
            "Bytes",
            "GuidChar36",
            "GuidBinary16",
            "DateOnly",
            "TimeOnly",
            "TimeSpan",
            "DateTime",
            "DateTimeOffset",
        ];

    private static Case For(string kind) =>
        kind switch
        {
            "Boolean" => new(
                c => c.Parameters.Add(true),
                ColumnTypes.Tiny,
                [1],
                ColumnTypes.Tiny,
                BinaryCharset,
                Ascii("1"),
                r => r.GetBoolean(0),
                true
            ),
            "Int16" => new(
                c => c.Parameters.Add((short)-2),
                ColumnTypes.Short,
                [0xFE, 0xFF],
                ColumnTypes.Short,
                BinaryCharset,
                Ascii("-2"),
                r => r.GetInt16(0),
                (short)-2
            ),
            "Int32" => new(
                c => c.Parameters.Add(70_000),
                ColumnTypes.Long,
                [0x70, 0x11, 0x01, 0x00],
                ColumnTypes.Long,
                BinaryCharset,
                Ascii("70000"),
                r => r.GetInt32(0),
                70_000
            ),
            "Int64" => new(
                c => c.Parameters.Add(9_000_000_000L),
                ColumnTypes.LongLong,
                BitConverter.GetBytes(9_000_000_000L),
                ColumnTypes.LongLong,
                BinaryCharset,
                Ascii("9000000000"),
                r => r.GetInt64(0),
                9_000_000_000L
            ),
            "Single" => new(
                c => c.Parameters.Add(1.5f),
                ColumnTypes.Float,
                [0x00, 0x00, 0xC0, 0x3F],
                ColumnTypes.Float,
                BinaryCharset,
                Ascii("1.5"),
                r => r.GetSingle(0),
                1.5f
            ),
            "Double" => new(
                c => c.Parameters.Add(0.25),
                ColumnTypes.Double,
                [0, 0, 0, 0, 0, 0, 0xD0, 0x3F],
                ColumnTypes.Double,
                BinaryCharset,
                Ascii("0.25"),
                r => r.GetDouble(0),
                0.25
            ),
            "Decimal" => new(
                c => c.Parameters.Add(-1234.50m),
                ColumnTypes.NewDecimal,
                LengthEncoded("-1234.50"),
                ColumnTypes.NewDecimal,
                BinaryCharset,
                Ascii("-1234.50"),
                r => DecimalText(r.GetDecimal(0)),
                "-1234.50"
            ),
            "String" => new(
                c => c.Parameters.Add("é"),
                ColumnTypes.VarString,
                LengthEncoded("é"),
                ColumnTypes.VarString,
                Utf8mb4,
                Encoding.UTF8.GetBytes("é"),
                r => r.GetString(0),
                "é"
            ),
            "Bytes" => new(
                c => c.Parameters.Add(new byte[] { 1, 0, 255 }),
                ColumnTypes.Blob,
                [3, 1, 0, 255],
                ColumnTypes.Blob,
                BinaryCharset,
                [1, 0, 255],
                r => Convert.ToHexString(r.GetBytes(0)),
                "0100FF"
            ),
            "GuidChar36" => new(
                c => c.Parameters.Add(SampleGuid),
                ColumnTypes.VarString,
                LengthEncoded(SampleGuid.ToString("D")),
                ColumnTypes.String,
                Utf8mb4,
                Ascii(SampleGuid.ToString("D")),
                r => r.GetGuid(0),
                SampleGuid
            ),
            "GuidBinary16" => new(
                c => c.Parameters.Add(SampleGuid),
                ColumnTypes.Blob,
                [16, .. Convert.FromHexString("0F8FAD5BD9CB469FA16570867728950E")],
                ColumnTypes.String,
                BinaryCharset,
                Convert.FromHexString("0F8FAD5BD9CB469FA16570867728950E"),
                r => r.GetGuid(0),
                SampleGuid,
                MySqlGuidFormat.Binary16
            ),
            "DateOnly" => new(
                c => c.Parameters.Add(new DateOnly(2026, 12, 9)),
                ColumnTypes.Date,
                [4, 0xEA, 0x07, 12, 9],
                ColumnTypes.Date,
                BinaryCharset,
                Ascii("2026-12-09"),
                r => r.GetDateOnly(0),
                new DateOnly(2026, 12, 9)
            ),
            "TimeOnly" => new(
                c => c.Parameters.Add(new TimeOnly(13, 14, 15).Add(TimeSpan.FromTicks(1_234_567))),
                ColumnTypes.Time,
                [12, 0, 0, 0, 0, 0, 13, 14, 15, .. UInt32(123_456)],
                ColumnTypes.Time,
                BinaryCharset,
                Ascii("13:14:15.123456"),
                r => r.GetTimeOnly(0),
                new TimeOnly(13, 14, 15).Add(TimeSpan.FromTicks(1_234_560))
            ),
            "TimeSpan" => new(
                c => c.Parameters.Add(-new TimeSpan(4, 4, 30, 15).Add(TimeSpan.FromTicks(10))),
                ColumnTypes.Time,
                [12, 1, 4, 0, 0, 0, 4, 30, 15, .. UInt32(1)],
                ColumnTypes.Time,
                BinaryCharset,
                Ascii("-100:30:15.000001"),
                r => r.GetTimeSpan(0),
                -new TimeSpan(4, 4, 30, 15).Add(TimeSpan.FromTicks(10))
            ),
            "DateTime" => new(
                c => c.Parameters.Add(new DateTime(2026, 12, 9, 10, 11, 12, DateTimeKind.Utc).AddTicks(3_456_789)),
                ColumnTypes.DateTime,
                [11, 0xEA, 0x07, 12, 9, 10, 11, 12, .. UInt32(345_678)],
                ColumnTypes.DateTime,
                BinaryCharset,
                Ascii("2026-12-09 10:11:12.345678"),
                r => DateTimeText(r.GetDateTime(0)),
                "2026-12-09T10:11:12.3456780 Unspecified"
            ),
            "DateTimeOffset" => new(
                c => c.Parameters.Add(new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.FromHours(7))),
                ColumnTypes.DateTime,
                [11, 0xEA, 0x07, 12, 9, 3, 0, 0, 0, 0, 0, 0],
                ColumnTypes.DateTime,
                BinaryCharset,
                Ascii("2026-12-09 03:00:00"),
                r => r.GetDateTimeOffset(0).ToString("O"),
                "2026-12-09T03:00:00.0000000+00:00"
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Round_trips_each_kind_through_byte_vectors(string kind)
    {
        Case @case = For(kind);

        var sent = new MySqlScriptedStream(Join(PrepareAnswer([], parameters: 1), Packet(1, Ok())));
        MySqlSourceOptions options = Options();
        options.GuidFormat = @case.GuidFormat;
        await using (var connection = MySqlConnection.ForStream(sent, options))
        {
            DatabaseCommand command = connection.CreateCommand("DO ?");
            @case.Add(command);
            await command.ExecuteAsync();
        }

        byte[] execute = Payloads(sent.Written)[1];
        // 0x17, statement id, flags, iteration count, null bitmap, new-params-bound, then the type and its sign flag.
        Assert.Equal(@case.ParameterType, execute[12]);
        Assert.Equal(0, execute[13]);
        Assert.Equal(@case.Value, execute[14..]);

        byte[][] columns = [Column("v", @case.ColumnType, @case.Charset)];
        Assert.Equal(@case.Expected, await ReadOneAsync(columns, @case.Value, text: false, @case.Read));
        Assert.Equal(@case.Expected, await ReadOneAsync(columns, Field(@case.Text), text: true, @case.Read));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Decimals_keep_their_value_or_refuse(bool text)
    {
        byte[][] columns = [Column("price", ColumnTypes.NewDecimal)];
        string thirtyZeros = "1.5" + new string('0', 29);
        Assert.Equal(1.5m, await ReadOneAsync(columns, LengthEncoded(thirtyZeros), text, r => r.GetDecimal(0)));
        string scale28 = "0." + new string('0', 27) + "1";
        Assert.Equal(
            0.0000000000000000000000000001m,
            await ReadOneAsync(columns, LengthEncoded(scale28), text, r => r.GetDecimal(0))
        );
        // A DECIMAL(65,28) value at or above 7.93 has more digits than decimal holds at scale 28: its zeros are dropped.
        string wide = "42.5" + new string('0', 27);
        Assert.Equal(42.5m, await ReadOneAsync(columns, LengthEncoded(wide), text, r => r.GetDecimal(0)));
        string largest = "-79228162514264337593543950335." + new string('0', 28);
        Assert.Equal(decimal.MinValue, await ReadOneAsync(columns, LengthEncoded(largest), text, r => r.GetDecimal(0)));

        foreach (
            string refused in new[]
            {
                "0." + new string('0', 28) + "1",
                "1" + new string('0', 29),
                "9.9999999999999999999999999999",
            }
        )
        {
            InvalidCastException e = await Assert.ThrowsAsync<InvalidCastException>(() =>
                ReadOneAsync(columns, LengthEncoded(refused), text, r => r.GetDecimal(0))
            );
            Assert.Contains("price", e.Message, StringComparison.Ordinal);
            Assert.Contains("DECIMAL", e.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(refused, e.Message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Decimals_round_like_csharp_only_while_the_provider_holds_the_connection(bool text)
    {
        byte[][] columns = [Column("price", ColumnTypes.NewDecimal)];
        string third = "33." + new string('3', 28);
        string quotient = "94966760.7787274453076923076923076923";
        string nines = "9." + new string('9', 28);
        Assert.Equal(100m / 3m, await ReadOneAsync(columns, LengthEncoded(third), text, r => r.GetDecimal(0), true));
        Assert.Equal(
            1234567890.123456789m / 13m,
            await ReadOneAsync(columns, LengthEncoded(quotient), text, r => r.GetDecimal(0), true)
        );
        Assert.Equal(10m, await ReadOneAsync(columns, LengthEncoded(nines), text, r => r.GetDecimal(0), true));
        Assert.Equal(1.5m, await ReadOneAsync(columns, LengthEncoded("1.5"), text, r => r.GetDecimal(0), true));
        await Assert.ThrowsAsync<InvalidCastException>(() =>
            ReadOneAsync(columns, LengthEncoded(third), text, r => r.GetDecimal(0))
        );

        // Rounding drops fractional digits only: a scale past 28 and an integer part past decimal's range still refuse.
        foreach (string refused in new[] { "0." + new string('0', 28) + "1", "1" + new string('0', 29) })
        {
            await Assert.ThrowsAsync<InvalidCastException>(() =>
                ReadOneAsync(columns, LengthEncoded(refused), text, r => r.GetDecimal(0), true)
            );
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Guids_are_judged_by_their_value(bool text)
    {
        byte[][] textColumn = [Column("g", ColumnTypes.String, Utf8mb4)];
        string shortGuid = SampleGuid.ToString("D")[..35];
        InvalidCastException e = await Assert.ThrowsAsync<InvalidCastException>(() =>
            ReadOneAsync(textColumn, LengthEncoded(shortGuid), text, r => r.GetGuid(0))
        );
        Assert.Contains("CHAR", e.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(shortGuid, e.Message, StringComparison.Ordinal);

        byte[][] binaryColumn = [Column("g", ColumnTypes.String, BinaryCharset)];
        byte[] fifteen = [15, .. new byte[15]];
        await Assert.ThrowsAsync<InvalidCastException>(() => ReadOneAsync(binaryColumn, fifteen, text, r => r.GetGuid(0)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Bit_one_and_year_and_unsigned_read(bool text)
    {
        byte[][] bit = [Column("flag", ColumnTypes.Bit, BinaryCharset, length: 1)];
        Assert.True(await ReadOneAsync(bit, [1, 1], text, r => r.GetBoolean(0)));
        Assert.False(await ReadOneAsync(bit, [1, 0], text, r => r.GetBoolean(0)));

        byte[][] year = [Column("y", ColumnTypes.Year)];
        byte[] yearValue = text ? LengthEncoded("2026") : UInt16(2026);
        Assert.Equal((short)2026, await ReadOneAsync(year, yearValue, text, r => r.GetInt16(0)));

        byte[][] unsigned = [Column("u", ColumnTypes.Long, flags: ColumnFlags.Unsigned)];
        byte[] unsignedValue = text ? LengthEncoded("4000000000") : UInt32(4_000_000_000);
        Assert.Equal(4_000_000_000L, await ReadOneAsync(unsigned, unsignedValue, text, r => r.GetInt64(0)));

        byte[][] single = [Column("f", ColumnTypes.Float)];
        byte[] singleValue = text ? LengthEncoded("1234570") : BitConverter.GetBytes(1234567f);
        Assert.Equal(text ? 1234570d : 1234567d, await ReadOneAsync(single, singleValue, text, r => r.GetDouble(0)));
    }

    // Decision 12: an INT or BIGINT column reads as a Boolean, 0 false and any other value true, as MySqlConnector reads it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Boolean_reads_every_integer(bool text)
    {
        byte[][] integer = [Column("i", ColumnTypes.Long)];
        Assert.False(
            await ReadOneAsync(integer, text ? LengthEncoded("0") : BitConverter.GetBytes(0), text, r => r.GetBoolean(0))
        );
        Assert.True(
            await ReadOneAsync(integer, text ? LengthEncoded("2") : BitConverter.GetBytes(2), text, r => r.GetBoolean(0))
        );
        Assert.True(
            await ReadOneAsync(integer, text ? LengthEncoded("-1") : BitConverter.GetBytes(-1), text, r => r.GetBoolean(0))
        );

        byte[][] big = [Column("b", ColumnTypes.LongLong)];
        Assert.False(await ReadOneAsync(big, text ? LengthEncoded("0") : BitConverter.GetBytes(0L), text, r => r.GetBoolean(0)));
        Assert.True(await ReadOneAsync(big, text ? LengthEncoded("2") : BitConverter.GetBytes(2L), text, r => r.GetBoolean(0)));

        byte[][] wide = [Column("u", ColumnTypes.LongLong, flags: ColumnFlags.Unsigned)];
        byte[] largest = text ? LengthEncoded("18446744073709551615") : BitConverter.GetBytes(ulong.MaxValue);
        Assert.True(await ReadOneAsync(wide, largest, text, r => r.GetBoolean(0)));

        byte[][] year = [Column("y", ColumnTypes.Year)];
        byte[] yearValue = text ? LengthEncoded("2026") : UInt16(2026);
        await Assert.ThrowsAsync<InvalidCastException>(() => ReadOneAsync(year, yearValue, text, r => r.GetBoolean(0)));
    }

    [Fact]
    public async Task Refusals_before_io()
    {
        var stream = new MySqlScriptedStream([]);
        int observed = 0;
        MySqlSourceOptions options = Options();
        options.WriteObserver = _ => observed++;
        await using var connection = MySqlConnection.ForStream(stream, options);
        DatabaseCommand command = connection.CreateCommand("DO ?");

        ArgumentException local = Assert.Throws<ArgumentException>(() =>
            command.Parameters.Add(new DateTime(2026, 12, 9, 10, 0, 0, DateTimeKind.Local))
        );
        Assert.Contains("ToUniversalTime", local.Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => command.Parameters.Add(TimeSpan.FromHours(839)));
        Assert.Throws<ArgumentException>(() => command.Parameters.Add(-TimeSpan.FromHours(839)));
        command.Parameters.Add(new TimeSpan(838, 59, 59));
        NotSupportedException array = Assert.Throws<NotSupportedException>(() => command.Parameters.AddArray<int>([1, 2]));
        Assert.Contains("IN (?, …)", array.Message, StringComparison.Ordinal);

        Assert.Equal(0, observed);
        Assert.Empty(stream.Written);
    }

    [Fact]
    public async Task Read_refusals_name_column_and_type()
    {
        await RefusedAsync("born", ColumnTypes.Date, [0], false, r => r.GetDateOnly(0), "0000");
        await RefusedAsync("born", ColumnTypes.Date, LengthEncoded("0000-00-00"), true, r => r.GetDateOnly(0), "0000");
        await RefusedAsync("born", ColumnTypes.Date, LengthEncoded("2026-00-10"), true, r => r.GetDateOnly(0), "2026");
        await RefusedAsync("seen", ColumnTypes.DateTime, [0], false, r => r.GetDateTime(0), "0000");
        await RefusedAsync(
            "seen",
            ColumnTypes.DateTime,
            LengthEncoded("0000-00-00 00:00:00"),
            true,
            r => r.GetDateTime(0),
            "0000"
        );
        byte[] twentyFiveHours = [8, 0, 1, 0, 0, 0, 1, 0, 0];
        await RefusedAsync("span", ColumnTypes.Time, twentyFiveHours, false, r => r.GetTimeOnly(0), "25");
        await RefusedAsync("span", ColumnTypes.Time, LengthEncoded("25:00:00"), true, r => r.GetTimeOnly(0), "25:");
        Assert.Equal(
            TimeSpan.FromHours(25),
            await ReadOneAsync([Column("span", ColumnTypes.Time)], twentyFiveHours, false, r => r.GetTimeSpan(0))
        );
        await RefusedAsync(
            "big",
            ColumnTypes.LongLong,
            BitConverter.GetBytes(1UL << 63),
            false,
            r => r.GetInt64(0),
            "9223372036854775808",
            ColumnFlags.Unsigned
        );
        byte[] stamp = [7, 0xEA, 0x07, 12, 9, 10, 0, 0];
        InvalidCastException zone = await RefusedAsync(
            "stamp",
            ColumnTypes.Timestamp,
            stamp,
            false,
            r => r.GetDateTimeOffset(0),
            "2026"
        );
        Assert.Contains("time_zone", zone.Message, StringComparison.Ordinal);
        Assert.Equal(
            new DateTime(2026, 12, 9, 10, 0, 0),
            await ReadOneAsync([Column("stamp", ColumnTypes.Timestamp)], stamp, false, r => r.GetDateTime(0))
        );
        InvalidCastException mismatch = await RefusedAsync(
            "n",
            ColumnTypes.Long,
            BitConverter.GetBytes(1),
            false,
            r => r.GetDateOnly(0),
            "\u0001"
        );
        Assert.Contains("GetDateOnly", mismatch.Message, StringComparison.Ordinal);
    }

    // A read that must fail naming the column and its server type, never the value.
    private static async Task<InvalidCastException> RefusedAsync(
        string name,
        byte type,
        byte[] value,
        bool text,
        Func<RowReader, object> read,
        string valueText,
        ushort flags = 0
    )
    {
        InvalidCastException e = await Assert.ThrowsAsync<InvalidCastException>(() =>
            ReadOneAsync([Column(name, type, flags: flags)], value, text, read)
        );
        Assert.Contains($"Column {name} ", e.Message, StringComparison.Ordinal);
        Assert.Contains(ColumnTypes.Describe(type), e.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(valueText, e.Message, StringComparison.Ordinal);
        return e;
    }

    // Reads one row of one column, its value given as the row's bytes, through the binary or the text protocol.
    private static async Task<T> ReadOneAsync<T>(
        byte[][] columns,
        byte[] value,
        bool text,
        Func<RowReader, T> read,
        bool roundDecimals = false
    )
    {
        byte[] row = text ? value : Join([0], new byte[(columns.Length + 9) / 8], value);
        byte[] script = Join(text ? [] : PrepareAnswer(columns), Header(columns), Packet(3, row), Packet(4, EndOfRows()));
        MySqlSourceOptions options = Options();
        options.ForceTextProtocolForTest = text;
        await using var connection = MySqlConnection.ForStream(new MySqlScriptedStream(script), options);
        connection.RoundsDecimals = roundDecimals;
        await using RowReader reader = await connection.CreateCommand("SELECT v FROM t").ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return read(reader);
    }

    private static MySqlSourceOptions Options() =>
        new()
        {
            Server = "localhost",
            UserId = "u",
            SslMode = MySqlSslMode.None,
        };

    // The answer to COM_STMT_PREPARE for statement 1: PREPARE_OK, then a definition per parameter and per column.
    private static byte[] PrepareAnswer(byte[][] columns, int parameters = 0)
    {
        var parts = new List<byte[]>
        {
            Packet(1, [0], UInt32(1), UInt16((ushort)columns.Length), UInt16((ushort)parameters), [0], UInt16(0)),
        };
        byte sequence = 2;
        for (int i = 0; i < parameters; i++)
        {
            parts.Add(Packet(sequence++, Column("?", ColumnTypes.VarString)));
        }

        foreach (byte[] column in columns)
        {
            parts.Add(Packet(sequence++, column));
        }

        return Join([.. parts]);
    }

    private static byte[] Header(byte[][] columns)
    {
        var parts = new List<byte[]> { Packet(1, LengthEncoded((ulong)columns.Length)) };
        byte sequence = 2;
        foreach (byte[] column in columns)
        {
            parts.Add(Packet(sequence++, column));
        }

        return Join([.. parts]);
    }

    private static byte[] Column(string name, byte type, ushort charset = BinaryCharset, ushort flags = 0, uint length = 11) =>
        Join(
            LengthEncoded("def"),
            LengthEncoded("darkraise_test"),
            LengthEncoded("t"),
            LengthEncoded("t"),
            LengthEncoded(name),
            LengthEncoded(name),
            [0x0C],
            UInt16(charset),
            UInt32(length),
            [type],
            UInt16(flags),
            [0],
            [0, 0]
        );

    private static byte[] Ok() => [0, 0, 0, 2, 0, 0, 0];

    private static byte[] EndOfRows() => [0xFE, 0, 0, 0x22, 0, 0, 0];

    private static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text);

    // A text-protocol field: its length, then its bytes.
    private static byte[] Field(byte[] value) => Join(LengthEncoded((ulong)value.Length), value);

    private static string DecimalText(decimal value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static string DateTimeText(DateTime value) => $"{value:O} {value.Kind}";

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
