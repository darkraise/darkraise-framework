using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Sqlite.Records;

namespace Darkraise.Tests.Data.Drivers.Sqlite.BTree;

// The record format as written (fileformat2 §2.1): the smallest serial type for each integer, the constants 0 and 1 in
// schema format 4 only, NaN stored as NULL, and a header whose size varint counts itself.
public sealed class RecordWriterTests
{
    private static readonly DatabaseLimits Limits = new();

    [Theory]
    [InlineData(0L, 8)]
    [InlineData(1L, 9)]
    [InlineData(2L, 1)]
    [InlineData(-1L, 1)]
    [InlineData(127L, 1)]
    [InlineData(-128L, 1)]
    [InlineData(128L, 2)]
    [InlineData(-129L, 2)]
    [InlineData(32_767L, 2)]
    [InlineData(-32_768L, 2)]
    [InlineData(32_768L, 3)]
    [InlineData(8_388_607L, 3)]
    [InlineData(-8_388_608L, 3)]
    [InlineData(8_388_608L, 4)]
    [InlineData(2_147_483_647L, 4)]
    [InlineData(-2_147_483_648L, 4)]
    [InlineData(2_147_483_648L, 5)]
    [InlineData(140_737_488_355_327L, 5)]
    [InlineData(-140_737_488_355_328L, 5)]
    [InlineData(140_737_488_355_328L, 6)]
    [InlineData(long.MaxValue, 6)]
    [InlineData(long.MinValue, 6)]
    public void An_integer_takes_the_smallest_serial_type_and_reads_back(long value, int serialType)
    {
        RecordView record = RecordView.Parse(RecordWriter.Write([SqliteValue.FromInt64(value)], 4, Limits), Limits);

        Assert.Equal(serialType, record.SerialType(0));
        Assert.Equal(value, record.GetInt64(0));
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(1L)]
    public void Schema_format_1_stores_0_and_1_as_one_byte_integers(long value)
    {
        RecordView record = RecordView.Parse(RecordWriter.Write([SqliteValue.FromInt64(value)], 1, Limits), Limits);

        Assert.Equal(1, record.SerialType(0));
        Assert.Equal(value, record.GetInt64(0));
    }

    [Fact]
    public void Every_kind_reads_back_as_written()
    {
        byte[] text = Encoding.UTF8.GetBytes("héllo");
        byte[] blob = [0, 1, 2, 0xFF];
        SqliteValue[] values =
        [
            SqliteValue.Null,
            SqliteValue.FromInt64(-5),
            SqliteValue.FromDouble(-2.5),
            SqliteValue.Text(text),
            SqliteValue.Blob(blob),
            SqliteValue.Text(ReadOnlyMemory<byte>.Empty),
            SqliteValue.Blob(ReadOnlyMemory<byte>.Empty),
        ];

        byte[] payload = RecordWriter.Write(values, 4, Limits);
        RecordView record = RecordView.Parse(payload, Limits);

        Assert.Equal(payload.Length, RecordWriter.Measure(values, 4));
        Assert.Equal(values.Length, record.Count);
        Assert.Equal(SqliteValueKind.Null, record.Kind(0));
        Assert.Equal(-5, record.GetInt64(1));
        Assert.Equal(7, record.SerialType(2));
        Assert.Equal(-2.5, record.GetDouble(2));
        Assert.Equal(SqliteValueKind.Text, record.Kind(3));
        Assert.Equal(text, record.Bytes(3).ToArray());
        Assert.Equal(SqliteValueKind.Blob, record.Kind(4));
        Assert.Equal(blob, record.Bytes(4).ToArray());
        Assert.Equal(13, record.SerialType(5));
        Assert.Equal(12, record.SerialType(6));
    }

    [Fact]
    public void NaN_is_stored_as_null()
    {
        RecordView record = RecordView.Parse(RecordWriter.Write([SqliteValue.FromDouble(double.NaN)], 4, Limits), Limits);

        Assert.Equal(0, record.SerialType(0));
    }

    // 126 one-byte serial types and a one-byte size make 127, the largest one-byte varint; one more column needs a
    // two-byte size, which itself makes the header one byte longer.
    [Theory]
    [InlineData(126, 127, 1)]
    [InlineData(127, 129, 2)]
    [InlineData(20_000, 20_003, 3)]
    public void The_header_size_counts_its_own_varint(int columns, int headerSize, int sizeLength)
    {
        SqliteValue[] values = Enumerable.Repeat(SqliteValue.Null, columns).ToArray();

        byte[] payload = RecordWriter.Write(values, 4, Limits);

        Assert.Equal(sizeLength, Varint.Read(payload, out long size));
        Assert.Equal(headerSize, size);
        Assert.Equal(headerSize, payload.Length);
        Assert.Equal(columns, RecordView.Parse(payload, Limits).Count);
    }

    [Fact]
    public void A_value_or_record_over_the_limits_is_refused()
    {
        var limits = new DatabaseLimits { MaxFieldBytes = 16, MaxRowBytes = 24 };

        Assert.Throws<ArgumentException>(() => RecordWriter.Write([SqliteValue.Blob(new byte[17])], 4, limits));
        Assert.Throws<ArgumentException>(() =>
            RecordWriter.Write([SqliteValue.Blob(new byte[16]), SqliteValue.Blob(new byte[8])], 4, limits)
        );
        RecordWriter.Write([SqliteValue.Blob(new byte[16])], 4, limits);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(127L)]
    [InlineData(128L)]
    [InlineData(16_383L)]
    [InlineData(16_384L)]
    [InlineData(0x00FF_FFFF_FFFF_FFFFL)]
    [InlineData(0x0100_0000_0000_0000L)]
    [InlineData(long.MaxValue)]
    [InlineData(-1L)]
    [InlineData(long.MinValue)]
    public void A_varint_reads_back_as_written(long value)
    {
        byte[] buffer = new byte[Varint.MaxLength];

        int written = Varint.Write(buffer, value);

        Assert.Equal(Varint.Length(value), written);
        Assert.Equal(written, Varint.Read(buffer.AsSpan(0, written), out long read));
        Assert.Equal(value, read);
    }
}
