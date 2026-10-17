using System.Buffers.Binary;

namespace Darkraise.Git.Objects;

// The table of contents shared by commit-graph and multi-pack-index files (git's chunk-format.c): entries of
// a 4-byte id and an 8-byte offset, closed by a zero id whose offset ends the last chunk.
internal static class ChunkTable
{
    private const int EntryLength = 12;

    // Returns null when the table is malformed: an early zero id, a misaligned or decreasing offset, a chunk
    // running into the trailing checksum, a duplicate id, or a non-zero closing id.
    public static Dictionary<uint, (int Offset, int Length)>? Read(byte[] data, int tableOffset, int count, int alignment)
    {
        if (tableOffset + (count + 1) * EntryLength > data.Length)
            return null;

        var chunks = new Dictionary<uint, (int Offset, int Length)>(count);
        var limit = (ulong)(data.Length - ObjectId.Length);
        for (var i = 0; i < count; i++)
        {
            var entry = data.AsSpan(tableOffset + i * EntryLength);
            var id = BinaryPrimitives.ReadUInt32BigEndian(entry);
            var offset = BinaryPrimitives.ReadUInt64BigEndian(entry[4..]);
            var next = BinaryPrimitives.ReadUInt64BigEndian(entry[(EntryLength + 4)..]);
            if (id == 0 || offset % (ulong)alignment != 0 || next < offset || next > limit)
                return null;
            if (!chunks.TryAdd(id, ((int)offset, (int)(next - offset))))
                return null;
        }

        var closing = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(tableOffset + count * EntryLength));
        return closing == 0 ? chunks : null;
    }

    public static uint Id(ReadOnlySpan<byte> name) => BinaryPrimitives.ReadUInt32BigEndian(name);
}
