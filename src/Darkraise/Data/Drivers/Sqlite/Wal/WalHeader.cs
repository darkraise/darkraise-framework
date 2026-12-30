using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Sqlite.Wal;

// The log's 32-byte header (fileformat2 §4.1). Its salts mark the frames of one run of the log: a restart writes a new
// header, and the frames an earlier run left behind no longer match it.
[Experimental("DRDATA001")]
internal sealed record WalHeader(int PageSize, uint Sequence, uint Salt1, uint Salt2, bool BigEndian, WalChecksum Checksum)
{
    public const int Size = 32;
    private const int SummedBytes = 24;
    private const uint Version = 3_007_000;

    // The low bit set means checksums over big-endian words; the engine writes little-endian ones and reads both.
    private const uint Magic = 0x377F0682;

    // The header of the run after this one: salt 1 incremented, salt 2 random (D7).
    public WalHeader Next() => Create(PageSize, Sequence + 1, Salt1 + 1);

    public static WalHeader First(int pageSize) => Create(pageSize, 0, RandomSalt());

    // False when the bytes are not a header, which SQLite reads as a log with no frames; a sound header of another
    // format version is refused.
    public static bool TryParse(ReadOnlySpan<byte> bytes, [NotNullWhen(true)] out WalHeader? header)
    {
        header = null;
        if (bytes.Length < Size)
            return false;
        uint magic = BinaryPrimitives.ReadUInt32BigEndian(bytes);
        uint pageSize = BinaryPrimitives.ReadUInt32BigEndian(bytes[8..]);
        if ((magic & ~1u) != Magic || pageSize is < 512 or > 65536 || !uint.IsPow2(pageSize))
            return false;
        bool bigEndian = (magic & 1) != 0;
        WalChecksum checksum = default(WalChecksum).Add(bytes[..SummedBytes], bigEndian);
        if (checksum != ReadChecksum(bytes[SummedBytes..]))
            return false;
        if (BinaryPrimitives.ReadUInt32BigEndian(bytes[4..]) != Version)
            throw SqliteFormat.Malformed("the write-ahead log's format version is unsupported");
        header = new WalHeader(
            (int)pageSize,
            BinaryPrimitives.ReadUInt32BigEndian(bytes[12..]),
            BinaryPrimitives.ReadUInt32BigEndian(bytes[16..]),
            BinaryPrimitives.ReadUInt32BigEndian(bytes[20..]),
            bigEndian,
            checksum
        );
        return true;
    }

    public byte[] ToBytes()
    {
        byte[] bytes = new byte[Size];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, BigEndian ? Magic | 1 : Magic);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(4), Version);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(8), (uint)PageSize);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(12), Sequence);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(16), Salt1);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(20), Salt2);
        WriteChecksum(bytes.AsSpan(SummedBytes), Checksum);
        return bytes;
    }

    internal static WalChecksum ReadChecksum(ReadOnlySpan<byte> bytes) =>
        new(BinaryPrimitives.ReadUInt32BigEndian(bytes), BinaryPrimitives.ReadUInt32BigEndian(bytes[4..]));

    internal static void WriteChecksum(Span<byte> bytes, WalChecksum checksum)
    {
        BinaryPrimitives.WriteUInt32BigEndian(bytes, checksum.First);
        BinaryPrimitives.WriteUInt32BigEndian(bytes[4..], checksum.Second);
    }

    private static WalHeader Create(int pageSize, uint sequence, uint salt1)
    {
        var header = new WalHeader(pageSize, sequence, salt1, RandomSalt(), false, default);
        return header with { Checksum = default(WalChecksum).Add(header.ToBytes().AsSpan(0, SummedBytes), false) };
    }

    private static uint RandomSalt() => (uint)Random.Shared.NextInt64(0, 1L << 32);
}
