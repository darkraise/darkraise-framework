using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Sqlite.Wal;

// The log's running checksum (fileformat2 §4.2): two sums over pairs of 32-bit words, read in the byte order the log's
// magic names. Each frame's continues the one before it, so a frame counts only when every earlier one does.
[Experimental("DRDATA001")]
internal readonly record struct WalChecksum(uint First, uint Second)
{
    // The length is a multiple of eight, as every span the format sums is.
    public WalChecksum Add(ReadOnlySpan<byte> bytes, bool bigEndian)
    {
        uint first = First;
        uint second = Second;
        for (; bytes.Length >= 8; bytes = bytes[8..])
        {
            first += Word(bytes, bigEndian) + second;
            second += Word(bytes[4..], bigEndian) + first;
        }
        return new WalChecksum(first, second);
    }

    private static uint Word(ReadOnlySpan<byte> bytes, bool bigEndian) =>
        bigEndian ? BinaryPrimitives.ReadUInt32BigEndian(bytes) : BinaryPrimitives.ReadUInt32LittleEndian(bytes);
}
