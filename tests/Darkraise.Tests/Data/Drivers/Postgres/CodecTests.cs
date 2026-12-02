using System.Buffers.Binary;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;
using Darkraise.Data.Drivers.Postgres.Protocol;

namespace Darkraise.Tests.Data.Drivers.Postgres;

// Values go out through PostgresParameterWriter into a Bind and come back through PostgresRowReader from a scripted
// DataRow of the written type, so each case covers the kind's written OID, its encoder and its getter.
public sealed class CodecTests
{
    private const uint Bool = 16;
    private const uint Name = 19;
    private const uint Int8 = 20;
    private const uint Int2 = 21;
    private const uint Int4 = 23;
    private const uint Text = 25;
    private const uint Json = 114;
    private const uint Xml = 142;
    private const uint Float4 = 700;
    private const uint Float8 = 701;
    private const uint Unknown = 705;
    private const uint Bpchar = 1042;
    private const uint Varchar = 1043;
    private const uint Date = 1082;
    private const uint Time = 1083;
    private const uint Timestamp = 1114;
    private const uint Timestamptz = 1184;
    private const uint Interval = 1186;
    private const uint Numeric = 1700;
    private const uint Jsonb = 3802;
    private const long EpochTicks = 630_822_816_000_000_000;

    public static TheoryData<ScalarKind, object, string?> Values =>
        new()
        {
            { ScalarKind.Boolean, true, "01" },
            { ScalarKind.Boolean, false, "00" },
            { ScalarKind.Int16, (short)-2, "FFFE" },
            { ScalarKind.Int16, short.MinValue, null },
            { ScalarKind.Int32, int.MaxValue, null },
            { ScalarKind.Int64, long.MinValue, null },
            { ScalarKind.Single, float.MaxValue, null },
            { ScalarKind.Single, -1.5f, "BFC00000" },
            { ScalarKind.Double, double.Epsilon, null },
            { ScalarKind.Double, double.NegativeInfinity, null },
            { ScalarKind.Decimal, 12.34m, "000200000000000200" + "0C0D48" },
            { ScalarKind.Decimal, decimal.MaxValue, null },
            { ScalarKind.Decimal, decimal.MinValue, null },
            { ScalarKind.Decimal, -0.0001m, null },
            { ScalarKind.Decimal, 0.0000000000000000000000000001m, null },
            { ScalarKind.Decimal, 1.0000000000000000000000000001m, null },
            { ScalarKind.Decimal, 123456789012345678901234.5678m, null },
            { ScalarKind.Decimal, 0m, null },
            { ScalarKind.Decimal, 100m, null },
            { ScalarKind.String, "é😀", null },
            { ScalarKind.String, "", null },
            { ScalarKind.Bytes, new byte[] { 0, 1, 255 }, "0001FF" },
            { ScalarKind.Bytes, Array.Empty<byte>(), "" },
            { ScalarKind.Guid, new Guid("00112233-4455-6677-8899-aabbccddeeff"), "00112233445566778899AABBCCDDEEFF" },
            { ScalarKind.DateOnly, new DateOnly(2000, 1, 1), "00000000" },
            { ScalarKind.DateOnly, new DateOnly(1, 1, 1), null },
            { ScalarKind.DateOnly, DateOnly.MaxValue, null },
            { ScalarKind.TimeOnly, new TimeOnly(TimeOnly.MaxValue.Ticks / 10 * 10), null },
            { ScalarKind.TimeOnly, TimeOnly.MinValue, "0000000000000000" },
            { ScalarKind.TimeSpan, TimeSpan.FromDays(-3), null },
            { ScalarKind.TimeSpan, new TimeSpan(1, 2, 3, 4, 5, 6), null },
            { ScalarKind.TimeSpan, new TimeSpan(-1, -2, -3, -4, -5, -6), null },
            { ScalarKind.TimeSpan, new TimeSpan(TimeSpan.MaxValue.Ticks / 10 * 10), null },
            { ScalarKind.TimeSpan, new TimeSpan(TimeSpan.MinValue.Ticks / 10 * 10), null },
            { ScalarKind.DateTime, new DateTime(2026, 11, 30, 1, 2, 3, DateTimeKind.Utc), null },
            { ScalarKind.DateTime, new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc), "0000000000000000" },
            { ScalarKind.DateTime, new DateTime(1, 1, 1, 0, 0, 0, DateTimeKind.Unspecified), null },
            { ScalarKind.DateTime, new DateTime(DateTime.MaxValue.Ticks / 10 * 10, DateTimeKind.Utc), null },
            { ScalarKind.DateTime, new DateTime(1999, 12, 31, 23, 59, 59, 999, 999, DateTimeKind.Unspecified), null },
            { ScalarKind.DateTimeOffset, new DateTimeOffset(2026, 11, 30, 1, 2, 3, TimeSpan.Zero), null },
        };

    public static TheoryData<string, uint, byte[], ScalarKind, string> Unrepresentable =>
        new()
        {
            { "numeric NaN", Numeric, Hex("0000" + "0000" + "C000" + "0000"), ScalarKind.Decimal, "NaN" },
            { "numeric Infinity", Numeric, Hex("0000" + "0000" + "D000" + "0000"), ScalarKind.Decimal, "Infinity" },
            { "numeric -Infinity", Numeric, Hex("0000" + "0000" + "F000" + "0000"), ScalarKind.Decimal, "Infinity" },
            // 10^32, beyond decimal's 7.9 * 10^28.
            { "numeric 1e32", Numeric, Hex("0001" + "0008" + "0000" + "0000" + "0001"), ScalarKind.Decimal, "1000000" },
            // Eight base-10000 digits whose weight puts the value past decimal.
            {
                "numeric 8 digits",
                Numeric,
                Hex("0008" + "0008" + "0000" + "0000" + "0001000100010001000100010001" + "0001"),
                ScalarKind.Decimal,
                "0001"
            },
            // A display scale of 29, beyond decimal's 28.
            { "numeric scale 29", Numeric, Hex("0000" + "0000" + "0000" + "001D"), ScalarKind.Decimal, "29" },
            { "date infinity", Date, Hex("7FFFFFFF"), ScalarKind.DateOnly, "infinity" },
            { "date -infinity", Date, Hex("80000000"), ScalarKind.DateOnly, "infinity" },
            {
                "timestamp year 10000",
                Timestamp,
                Int64((DateTime.MaxValue.Ticks + 1 - EpochTicks) / 10),
                ScalarKind.DateTime,
                "10000"
            },
            { "timestamptz infinity", Timestamptz, Int64(long.MaxValue), ScalarKind.DateTimeOffset, "infinity" },
            { "time 24:00:00", Time, Int64(86_400_000_000), ScalarKind.TimeOnly, "24:00" },
            { "interval with months", Interval, Hex("0000000000000000" + "00000000" + "00000001"), ScalarKind.TimeSpan, "mon" },
            {
                "interval beyond TimeSpan",
                Interval,
                Hex("0000000000000000" + "7FFFFFFF" + "00000000"),
                ScalarKind.TimeSpan,
                "2147483647"
            },
            { "float8 into GetSingle", Float8, Hex("3FF0000000000000"), ScalarKind.Single, "1" },
            { "int8 past Int32", Int8, Int64(1L << 40), ScalarKind.Int32, "1099511627776" },
            { "int8 past Int16", Int8, Int64(-40_000), ScalarKind.Int16, "40000" },
            { "int4 past Int16", Int4, Hex("00011170"), ScalarKind.Int16, "70000" },
        };

    // Spec §3.5's reads beyond each kind's own written type: integers of any width (range-checked), float4 widened to
    // Double, every text-like type into String, and time into TimeSpan.
    public static TheoryData<string, uint, byte[], ScalarKind, object> Accepted =>
        new()
        {
            { "int2 into Int32", Int2, Hex("FFFE"), ScalarKind.Int32, -2 },
            { "int2 into Int64", Int2, Hex("FFFE"), ScalarKind.Int64, -2L },
            { "int4 into Int16", Int4, Hex("0000012C"), ScalarKind.Int16, (short)300 },
            { "int4 into Int64", Int4, Hex("FFFFFFFB"), ScalarKind.Int64, -5L },
            { "int8 into Int16", Int8, Int64(-5), ScalarKind.Int16, (short)-5 },
            { "int8 into Int32", Int8, Int64(70_000), ScalarKind.Int32, 70_000 },
            { "float4 into Single", Float4, Hex("3FC00000"), ScalarKind.Single, 1.5f },
            { "float4 into Double", Float4, Hex("3FC00000"), ScalarKind.Double, 1.5 },
            { "float4 into Double, not exact", Float4, Hex("3DCCCCCD"), ScalarKind.Double, (double)0.1f },
            { "varchar", Varchar, "abc"u8.ToArray(), ScalarKind.String, "abc" },
            { "bpchar", Bpchar, "ab "u8.ToArray(), ScalarKind.String, "ab " },
            { "name", Name, "pg_class"u8.ToArray(), ScalarKind.String, "pg_class" },
            { "json", Json, "{\"a\": 1}"u8.ToArray(), ScalarKind.String, "{\"a\": 1}" },
            { "xml", Xml, "<a/>"u8.ToArray(), ScalarKind.String, "<a/>" },
            { "unknown", Unknown, "lit"u8.ToArray(), ScalarKind.String, "lit" },
            { "text", Text, "é"u8.ToArray(), ScalarKind.String, "é" },
            { "time into TimeSpan", Time, Int64(3_723_000_004), ScalarKind.TimeSpan, new TimeSpan(37_230_000_040) },
        };

    [Theory]
    [MemberData(nameof(Values))]
    public async Task Each_kind_round_trips_its_binary_form(ScalarKind kind, object value, string? expectedHex)
    {
        (uint oid, byte[]? encoded) = Encode(parameters => Add(parameters, kind, value));
        Assert.NotNull(encoded);
        if (expectedHex is not null)
        {
            Assert.Equal(expectedHex, Convert.ToHexString(encoded));
        }

        object decoded = await DecodeAsync(oid, encoded, reader => Get(reader, kind));

        Assert.Equal(value, decoded);
        if (value is DateTime written)
        {
            Assert.Equal(written.Kind, ((DateTime)decoded).Kind);
        }
    }

    [Theory]
    [MemberData(nameof(Unrepresentable))]
    public async Task Unrepresentable_values_throw_invalid_cast_without_the_value(
        string label,
        uint oid,
        byte[] data,
        ScalarKind getter,
        string valueText
    )
    {
        InvalidCastException error = await Assert.ThrowsAsync<InvalidCastException>(() =>
            DecodeAsync(oid, data, reader => Get(reader, getter))
        );

        Assert.Contains(Describe(oid), error.Message, StringComparison.Ordinal);
        Assert.Contains("column v", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(error.Message.Contains(valueText, StringComparison.Ordinal), $"{label}: {error.Message}");
    }

    [Theory]
    [MemberData(nameof(Accepted))]
    public async Task Each_getter_reads_every_type_it_accepts(
        string label,
        uint oid,
        byte[] data,
        ScalarKind getter,
        object expected
    )
    {
        object read = await DecodeAsync(oid, data, reader => Get(reader, getter));

        Assert.True(expected.Equals(read), $"{label}: {read} ({read.GetType().Name})");
    }

    [Fact]
    public async Task DateTime_kind_selects_the_type()
    {
        Assert.Equal(Timestamptz, Encode(p => p.Add(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc))).Oid);
        Assert.Equal(Timestamp, Encode(p => p.Add(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Unspecified))).Oid);
        Assert.Equal(Timestamptz, Encode(p => p.AddNull(ScalarKind.DateTime)).Oid);
        Assert.Null(Encode(p => p.AddNull(ScalarKind.DateTime)).Value);

        var parameters = new PostgresParameterWriter(new DatabaseLimits());
        ArgumentException local = Assert.Throws<ArgumentException>(() =>
            parameters.Add(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Local))
        );
        Assert.Contains("ToUniversalTime", local.Message, StringComparison.Ordinal);
        Assert.Equal(0, parameters.Count);

        var instant = new DateTimeOffset(2026, 11, 30, 3, 2, 3, TimeSpan.FromHours(2));
        (uint oid, byte[]? encoded) = Encode(p => p.Add(instant));
        Assert.Equal(Timestamptz, oid);
        Assert.Equal(Encode(p => p.Add(instant.UtcDateTime)).Value, encoded);
        DateTimeOffset read = await DecodeAsync(oid, encoded, reader => reader.GetDateTimeOffset(0));
        Assert.Equal(instant, read);
        Assert.Equal(TimeSpan.Zero, read.Offset);
    }

    [Fact]
    public async Task Jsonb_version_byte_is_checked()
    {
        Assert.Equal("{\"a\": 1}", await DecodeAsync(Jsonb, [1, .. "{\"a\": 1}"u8], reader => reader.GetString(0)));
        await Assert.ThrowsAsync<DatabaseProtocolException>(() =>
            DecodeAsync(Jsonb, [2, .. "{}"u8], reader => reader.GetString(0))
        );
        await Assert.ThrowsAsync<DatabaseProtocolException>(() => DecodeAsync(Jsonb, [], reader => reader.GetString(0)));
    }

    [Fact]
    public async Task Fixed_size_values_of_the_wrong_length_are_protocol_errors()
    {
        await Assert.ThrowsAsync<DatabaseProtocolException>(() => DecodeAsync(Bool, [1, 0], reader => reader.GetBoolean(0)));
        await Assert.ThrowsAsync<DatabaseProtocolException>(() => DecodeAsync(Int2, [1], reader => reader.GetInt64(0)));
        await Assert.ThrowsAsync<DatabaseProtocolException>(() =>
            DecodeAsync(Numeric, Hex("0002" + "0000" + "0000" + "0000" + "0001"), reader => reader.GetDecimal(0))
        );
        await Assert.ThrowsAsync<DatabaseProtocolException>(() =>
            DecodeAsync(Numeric, Hex("0001" + "0000" + "0000" + "0000" + "2710"), reader => reader.GetDecimal(0))
        );
    }

    private static void Add(ParameterWriter parameters, ScalarKind kind, object value)
    {
        switch (kind)
        {
            case ScalarKind.Boolean:
                parameters.Add((bool)value);
                break;
            case ScalarKind.Int16:
                parameters.Add((short)value);
                break;
            case ScalarKind.Int32:
                parameters.Add((int)value);
                break;
            case ScalarKind.Int64:
                parameters.Add((long)value);
                break;
            case ScalarKind.Single:
                parameters.Add((float)value);
                break;
            case ScalarKind.Double:
                parameters.Add((double)value);
                break;
            case ScalarKind.Decimal:
                parameters.Add((decimal)value);
                break;
            case ScalarKind.String:
                parameters.Add((string)value);
                break;
            case ScalarKind.Bytes:
                parameters.Add((byte[])value);
                break;
            case ScalarKind.Guid:
                parameters.Add((Guid)value);
                break;
            case ScalarKind.DateOnly:
                parameters.Add((DateOnly)value);
                break;
            case ScalarKind.TimeOnly:
                parameters.Add((TimeOnly)value);
                break;
            case ScalarKind.DateTime:
                parameters.Add((DateTime)value);
                break;
            case ScalarKind.DateTimeOffset:
                parameters.Add((DateTimeOffset)value);
                break;
            case ScalarKind.TimeSpan:
                parameters.Add((TimeSpan)value);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    private static object Get(RowReader reader, ScalarKind kind) =>
        kind switch
        {
            ScalarKind.Boolean => reader.GetBoolean(0),
            ScalarKind.Int16 => reader.GetInt16(0),
            ScalarKind.Int32 => reader.GetInt32(0),
            ScalarKind.Int64 => reader.GetInt64(0),
            ScalarKind.Single => reader.GetSingle(0),
            ScalarKind.Double => reader.GetDouble(0),
            ScalarKind.Decimal => reader.GetDecimal(0),
            ScalarKind.String => reader.GetString(0),
            ScalarKind.Bytes => reader.GetBytes(0),
            ScalarKind.Guid => reader.GetGuid(0),
            ScalarKind.DateOnly => reader.GetDateOnly(0),
            ScalarKind.TimeOnly => reader.GetTimeOnly(0),
            ScalarKind.DateTime => reader.GetDateTime(0),
            ScalarKind.DateTimeOffset => reader.GetDateTimeOffset(0),
            ScalarKind.TimeSpan => reader.GetTimeSpan(0),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

    // The single parameter's type and value bytes (null for a NULL) as they go into the Bind.
    internal static (uint Oid, byte[]? Value) Encode(Action<ParameterWriter> add)
    {
        var parameters = new PostgresParameterWriter(new DatabaseLimits());
        add(parameters);
        Assert.Equal(1, parameters.Count);
        Span<uint> types = stackalloc uint[1];
        parameters.WriteTypes(types);
        using var writer = new MessageWriter();
        writer.BeginBind("", "", [1], 1);
        parameters.WriteValues(writer);
        writer.EndBind([1]);

        // 'B', length, two empty names, one format code, one parameter count, then the value's length and bytes.
        ReadOnlySpan<byte> bind = writer.Written.Span;
        const int valueStart = 1 + 4 + 1 + 1 + 2 + 2 + 2;
        int length = BinaryPrimitives.ReadInt32BigEndian(bind[valueStart..]);
        return (types[0], length < 0 ? null : bind.Slice(valueStart + 4, length).ToArray());
    }

    // Reads `value` as column v of type `oid` through the reader of a scripted connection.
    private static async Task<T> DecodeAsync<T>(uint oid, byte[]? value, Func<RowReader, T> get)
    {
        byte[] answer = Backend.Join(
            Backend.Message('1'),
            Backend.Message('2'),
            Backend.Message('T', Backend.Int16(1), Backend.Column("v", (int)oid, -1)),
            Backend.Message(
                'D',
                Backend.Int16(1),
                value is null ? Backend.Int32(-1) : Backend.Join(Backend.Int32(value.Length), value)
            ),
            Backend.Message('C', Backend.CString("SELECT 1")),
            Backend.Message('Z', [(byte)'I'])
        );
        var options = new PostgresSourceOptions
        {
            Host = "127.0.0.1",
            Username = "user",
            SslMode = PostgresSslMode.Disable,
        };
        await using PostgresConnection connection = PostgresConnection.ForStream(new ScriptedStream(answer), options);
        await using RowReader reader = await connection.CreateCommand("SELECT v").ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return get(reader);
    }

    private static string Describe(uint oid) =>
        oid switch
        {
            Numeric => "numeric",
            Date => "date",
            Time => "time",
            Timestamp => "timestamp",
            Timestamptz => "timestamptz",
            Interval => "interval",
            Float8 => "float8",
            Int2 => "int2",
            Int4 => "int4",
            Int8 => "int8",
            _ => throw new ArgumentOutOfRangeException(nameof(oid)),
        };

    private static byte[] Hex(string hex) => Convert.FromHexString(hex);

    private static byte[] Int64(long value)
    {
        byte[] bytes = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(bytes, value);
        return bytes;
    }
}
