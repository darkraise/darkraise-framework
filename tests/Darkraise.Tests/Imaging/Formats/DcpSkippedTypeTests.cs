using System.Buffers.Binary;
using Darkraise.Imaging.Formats.Dcp;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class DcpSkippedTypeTests
{
    // IFD (13) and the BigTIFF types (16-18) have no size in a DCP, so an entry of one is skipped whatever its offset,
    // as the reader did before it moved onto the shared TIFF reader.
    [Theory]
    [InlineData(13)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(18)]
    public void An_entry_of_a_type_dcp_has_no_size_for_is_skipped_whatever_its_offset(int type)
    {
        DcpProfile profile = DcpReader.Read(Profile((ushort)type, 0xFFFF_FF00, count: 2));
        Assert.Equal([1f, 0, 0, 0, 1f, 0, 0, 0, 1f], profile.ColorMatrix1);
    }

    [Fact]
    public void An_entry_of_a_type_dcp_reads_is_still_range_checked()
    {
        var thrown = Assert.Throws<MalformedFileException>(() => DcpReader.Read(Profile(4, 0xFFFF_FF00, count: 2)));
        Assert.Contains("tag 0xC000 points at 4294967040+8", thrown.Message, StringComparison.Ordinal);
    }

    // "II", the DCP magic, and one IFD at 8: tag 0xC000 of the given type, out of line at the given offset, and
    // ColorMatrix1 (nine SRATIONALs, the identity).
    private static byte[] Profile(ushort type, uint offset, uint count)
    {
        const int ifdAt = 8;
        const int dataAt = ifdAt + 2 + (2 * 12) + 4;
        var file = new byte[dataAt + (9 * 8)];
        "II"u8.CopyTo(file);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(2), 0x4352);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), ifdAt);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(ifdAt), 2);
        Entry(file.AsSpan(ifdAt + 2), 0xC000, type, count, offset);
        Entry(file.AsSpan(ifdAt + 14), 0xC621, 10, 9, dataAt);
        for (int i = 0; i < 9; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(dataAt + (8 * i)), i % 4 == 0 ? 1 : 0);
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(dataAt + (8 * i) + 4), 1);
        }

        return file;
    }

    private static void Entry(Span<byte> at, ushort tag, ushort type, uint count, uint value)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(at, tag);
        BinaryPrimitives.WriteUInt16LittleEndian(at[2..], type);
        BinaryPrimitives.WriteUInt32LittleEndian(at[4..], count);
        BinaryPrimitives.WriteUInt32LittleEndian(at[8..], value);
    }
}
