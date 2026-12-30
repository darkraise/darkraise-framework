using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Sqlite.Wal;

// One frame (fileformat2 §4.1): the page's number, the database's page count when the frame ends a commit (zero
// otherwise), the header's salts and the running checksum, then the page. Frames are numbered from 1.
[Experimental("DRDATA001")]
internal static class WalFrame
{
    public const int HeaderSize = 24;
    private const int SummedBytes = 8;

    public static int Size(int pageSize) => HeaderSize + pageSize;

    public static long Offset(uint frame, int pageSize) => WalHeader.Size + (long)(frame - 1) * Size(pageSize);

    // Writes the frame that follows the running checksum and returns the checksum it ends with.
    public static WalChecksum Write(
        Span<byte> frame,
        WalHeader header,
        uint page,
        uint commitPageCount,
        ReadOnlySpan<byte> content,
        WalChecksum running
    )
    {
        BinaryPrimitives.WriteUInt32BigEndian(frame, page);
        BinaryPrimitives.WriteUInt32BigEndian(frame[4..], commitPageCount);
        BinaryPrimitives.WriteUInt32BigEndian(frame[8..], header.Salt1);
        BinaryPrimitives.WriteUInt32BigEndian(frame[12..], header.Salt2);
        content.CopyTo(frame[HeaderSize..]);
        WalChecksum checksum = running.Add(frame[..SummedBytes], header.BigEndian).Add(content, header.BigEndian);
        WalHeader.WriteChecksum(frame[16..], checksum);
        return checksum;
    }

    // Whether the frame belongs to the header's run and follows the running checksum, which then moves past it.
    public static bool TryRead(
        ReadOnlySpan<byte> frame,
        WalHeader header,
        ref WalChecksum running,
        out uint page,
        out uint commitPageCount
    )
    {
        page = BinaryPrimitives.ReadUInt32BigEndian(frame);
        commitPageCount = BinaryPrimitives.ReadUInt32BigEndian(frame[4..]);
        if (page == 0 || !HasSalts(frame, header))
            return false;
        WalChecksum checksum = running.Add(frame[..SummedBytes], header.BigEndian).Add(frame[HeaderSize..], header.BigEndian);
        if (checksum != WalHeader.ReadChecksum(frame[16..]))
            return false;
        running = checksum;
        return true;
    }

    public static bool HasSalts(ReadOnlySpan<byte> frame, WalHeader header) =>
        BinaryPrimitives.ReadUInt32BigEndian(frame[8..]) == header.Salt1
        && BinaryPrimitives.ReadUInt32BigEndian(frame[12..]) == header.Salt2;
}
