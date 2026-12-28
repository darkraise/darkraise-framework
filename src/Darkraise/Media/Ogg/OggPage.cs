using System.Buffers.Binary;

namespace Darkraise.Media.Ogg;

/// <summary>A page of an Ogg file (RFC 3533).</summary>
/// <param name="Offset">Where it begins in the file.</param>
/// <param name="Flags">Whether it continues a packet, and begins or ends its stream.</param>
/// <param name="Granule">How far its stream is when the last packet that ends on it is decoded; -1 when none does.</param>
/// <param name="Serial">The number of its stream.</param>
/// <param name="Sequence">How many pages of its stream are before it.</param>
/// <param name="Lacing">The lengths of the parts of packets.</param>
/// <param name="BodyLength">How many bytes these have together.</param>
internal sealed record OggPage(long Offset, byte Flags, long Granule, uint Serial, uint Sequence, byte[] Lacing, int BodyLength)
{
    internal const int HeadLength = 27;
    internal const int MostHead = HeadLength + 255;
    internal const byte Continued = 1;
    internal const byte First = 2;
    internal const byte Last = 4;

    private const int ChecksumAt = 22;
    private const uint Polynomial = 0x04C11DB7;

    private static readonly uint[] s_table = MakeTable();

    internal long BodyOffset => Offset + HeadLength + Lacing.Length;

    internal long End => BodyOffset + BodyLength;

    internal bool IsContinued => (Flags & Continued) != 0;

    internal bool IsFirst => (Flags & First) != 0;

    internal bool IsLast => (Flags & Last) != 0;

    /// <summary>Reads the start of a page; null when it is none.</summary>
    internal static OggPage? ReadHead(ReadOnlySpan<byte> data, long offset)
    {
        if (data.Length < HeadLength || !data.StartsWith("OggS"u8) || data[4] != 0 || data.Length < HeadLength + data[26])
            return null;
        byte[] lacing = data.Slice(HeadLength, data[26]).ToArray();
        int length = 0;
        foreach (byte part in lacing)
            length += part;
        return new OggPage(
            offset,
            data[5],
            BinaryPrimitives.ReadInt64LittleEndian(data[6..]),
            BinaryPrimitives.ReadUInt32LittleEndian(data[14..]),
            BinaryPrimitives.ReadUInt32LittleEndian(data[18..]),
            lacing,
            length
        );
    }

    /// <summary>Whether the checksum of a page is right.</summary>
    internal static bool IsWhole(ReadOnlySpan<byte> page) =>
        BinaryPrimitives.ReadUInt32LittleEndian(page[ChecksumAt..]) == Checksum(page);

    /// <summary>Puts the checksum into a page.</summary>
    internal static void Seal(Span<byte> page) => BinaryPrimitives.WriteUInt32LittleEndian(page[ChecksumAt..], Checksum(page));

    private static uint Checksum(ReadOnlySpan<byte> page)
    {
        uint sum = 0;
        for (int i = 0; i < page.Length; i++)
        {
            byte one = i is >= ChecksumAt and < ChecksumAt + 4 ? (byte)0 : page[i];
            sum = sum << 8 ^ s_table[sum >> 24 ^ one];
        }

        return sum;
    }

    private static uint[] MakeTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < table.Length; i++)
        {
            uint value = i << 24;
            for (int bit = 0; bit < 8; bit++)
                value = value << 1 ^ ((value & 0x80000000) != 0 ? Polynomial : 0);
            table[i] = value;
        }

        return table;
    }
}
