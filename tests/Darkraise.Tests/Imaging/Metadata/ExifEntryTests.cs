using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging.Metadata;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Metadata;

public sealed class ExifEntryTests
{
    public static TheoryData<ushort, bool> TypesAndOrders()
    {
        var data = new TheoryData<ushort, bool>();
        for (ushort type = 1; type <= 12; type++)
        {
            data.Add(type, true);
            data.Add(type, false);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(TypesAndOrders))]
    public void TryGet_reads_every_type(ushort type, bool littleEndian)
    {
        var (raw, count) = Encode(type, littleEndian);
        var entry = ExifEntry.Create(0x1234, type, count, raw, littleEndian);

        Assert.Equal(type is 1 or 7, entry.TryGetBytes(out var bytes));
        Assert.Equal(type is 1 or 7 ? raw : [], bytes);
        Assert.Equal(type == 6, entry.TryGetSBytes(out var sbytes));
        Assert.Equal(type == 6 ? [-128, 0, 127] : [], sbytes);
        Assert.Equal(type == 2, entry.TryGetAscii(out var ascii));
        Assert.Equal(type == 2 ? "Café" : "", ascii);
        Assert.Equal(type == 3, entry.TryGetUInt16s(out var u16));
        Assert.Equal(type == 3 ? [1, 0x1234, 65535] : [], u16);
        Assert.Equal(type == 8, entry.TryGetInt16s(out var i16));
        Assert.Equal(type == 8 ? [-2, 32767] : [], i16);
        Assert.Equal(type == 4, entry.TryGetUInt32s(out var u32));
        Assert.Equal(type == 4 ? [1, 0x12345678, uint.MaxValue] : [], u32);
        Assert.Equal(type == 9, entry.TryGetInt32s(out var i32));
        Assert.Equal(type == 9 ? [int.MinValue, 5] : [], i32);
        Assert.Equal(type == 5, entry.TryGetRationals(out var rationals));
        Assert.Equal(type == 5 ? [(1u, 3u), (300u, 100u)] : [], rationals);
        Assert.Equal(type == 10, entry.TryGetSRationals(out var srationals));
        Assert.Equal(type == 10 ? [(-1, 3), (5, -10)] : [], srationals);
        Assert.Equal(type == 11, entry.TryGetSingles(out var singles));
        Assert.Equal(type == 11 ? [1.5f, -0.25f] : [], singles);
        Assert.Equal(type == 12, entry.TryGetDoubles(out var doubles));
        Assert.Equal(type == 12 ? [Math.PI, -1e300] : [], doubles);
        Assert.False(entry.TryGetUInt64s(out _));
        Assert.False(entry.TryGetInt64s(out _));
        Assert.False(entry.IsDeferred);
        Assert.Equal(count, entry.Count);
    }

    // A count damaged far above the source's length allocates nothing before the read fails (A18).
    [Fact]
    public void Deferred_value_past_the_source_allocates_nothing()
    {
        ExifEntry entry = ExifEntry.Deferred(0x010F, 2, 5_898_250, 224, littleEndian: true);
        using IByteSource source = ByteSource.FromMemory(new byte[986]);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<MalformedFileException>(() => entry.ReadValue(source));
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 65_536);
    }

    [Fact]
    public void Ascii_that_is_not_utf8_reads_as_latin1()
    {
        var entry = ExifEntry.Create(ExifTags.Artist, 2, 5, [(byte)'C', (byte)'a', (byte)'f', 0xE9, 0]);

        Assert.True(entry.TryGetAscii(out var text));
        Assert.Equal("Café", text);
    }

    [Fact]
    public void Deferred_entry_reads_from_source()
    {
        var bytes = new byte[2 * 1024 * 1024];
        new Random(5).NextBytes(bytes);
        using var source = ByteSource.FromMemory(bytes);
        const uint count = 1024 * 1024;
        var entry = ExifEntry.Deferred(ExifTags.OriginalRawFileData, 7, count, valueOffset: 100, littleEndian: true);

        Assert.True(entry.IsDeferred);
        Assert.True(entry.Value.IsEmpty);
        Assert.Equal(100, entry.ValueOffset);
        Assert.Equal(bytes.AsSpan(100, (int)count).ToArray(), entry.ReadValue(source));
        Assert.False(entry.TryGetBytes(out _));
    }

    [Fact]
    public void Deferred_entry_past_the_source_end_is_malformed()
    {
        using var source = ByteSource.FromMemory(new byte[64]);
        var entry = ExifEntry.Deferred(ExifTags.OriginalRawFileData, 7, 32, valueOffset: 40, littleEndian: true);

        Assert.Throws<MalformedFileException>(() => entry.ReadValue(source));
    }

    [Fact]
    public void Unknown_type_keeps_value_field()
    {
        byte[] field = [0x01, 0x02, 0x03, 0x04];
        var entry = ExifEntry.Create(0xBEEF, 99, 3, field);

        Assert.Equal(field, entry.Value.ToArray());
        Assert.Equal(3UL, entry.Count);
        Assert.False(entry.TryGetBytes(out _));
        Assert.False(entry.TryGetSBytes(out _));
        Assert.False(entry.TryGetAscii(out _));
        Assert.False(entry.TryGetUInt16s(out _));
        Assert.False(entry.TryGetInt16s(out _));
        Assert.False(entry.TryGetUInt32s(out _));
        Assert.False(entry.TryGetInt32s(out _));
        Assert.False(entry.TryGetUInt64s(out _));
        Assert.False(entry.TryGetInt64s(out _));
        Assert.False(entry.TryGetRationals(out _));
        Assert.False(entry.TryGetSRationals(out _));
        Assert.False(entry.TryGetSingles(out _));
        Assert.False(entry.TryGetDoubles(out _));
    }

    [Fact]
    public void Create_refuses_a_value_of_the_wrong_length()
    {
        Assert.Throws<ArgumentException>(() => ExifEntry.Create(ExifTags.Orientation, 3, 1, new byte[3]));
    }

    private static (byte[] Raw, uint Count) Encode(ushort type, bool little)
    {
        var buffer = new List<byte>();
        void U16(ushort v)
        {
            var b = new byte[2];
            if (little)
                BinaryPrimitives.WriteUInt16LittleEndian(b, v);
            else
                BinaryPrimitives.WriteUInt16BigEndian(b, v);
            buffer.AddRange(b);
        }
        void U32(uint v)
        {
            var b = new byte[4];
            if (little)
                BinaryPrimitives.WriteUInt32LittleEndian(b, v);
            else
                BinaryPrimitives.WriteUInt32BigEndian(b, v);
            buffer.AddRange(b);
        }
        void U64(ulong v)
        {
            var b = new byte[8];
            if (little)
                BinaryPrimitives.WriteUInt64LittleEndian(b, v);
            else
                BinaryPrimitives.WriteUInt64BigEndian(b, v);
            buffer.AddRange(b);
        }

        uint count;
        switch (type)
        {
            case 1:
                buffer.AddRange([0, 1, 255]);
                count = 3;
                break;
            case 2:
                buffer.AddRange(Encoding.UTF8.GetBytes("Café\0"));
                count = (uint)buffer.Count;
                break;
            case 3:
                U16(1);
                U16(0x1234);
                U16(65535);
                count = 3;
                break;
            case 4:
                U32(1);
                U32(0x12345678);
                U32(uint.MaxValue);
                count = 3;
                break;
            case 5:
                U32(1);
                U32(3);
                U32(300);
                U32(100);
                count = 2;
                break;
            case 6:
                buffer.AddRange([0x80, 0x00, 0x7F]);
                count = 3;
                break;
            case 7:
                buffer.AddRange("0230"u8.ToArray());
                count = 4;
                break;
            case 8:
                U16(unchecked((ushort)-2));
                U16(32767);
                count = 2;
                break;
            case 9:
                U32(unchecked((uint)int.MinValue));
                U32(5);
                count = 2;
                break;
            case 10:
                U32(unchecked((uint)-1));
                U32(3);
                U32(5);
                U32(unchecked((uint)-10));
                count = 2;
                break;
            case 11:
                U32(BitConverter.SingleToUInt32Bits(1.5f));
                U32(BitConverter.SingleToUInt32Bits(-0.25f));
                count = 2;
                break;
            case 12:
                U64(BitConverter.DoubleToUInt64Bits(Math.PI));
                U64(BitConverter.DoubleToUInt64Bits(-1e300));
                count = 2;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(type));
        }

        return (buffer.ToArray(), count);
    }
}
