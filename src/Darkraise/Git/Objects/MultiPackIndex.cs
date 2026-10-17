using System.Buffers.Binary;
using System.Text;

namespace Darkraise.Git.Objects;

// A single objects/pack/multi-pack-index (git's midx.c, version 1, SHA-1). Read whole into memory, so no
// handle outlives TryRead. Incremental chains never reach this class: ObjectStoreSupport reports them first.
internal sealed class MultiPackIndex
{
    private const int HeaderLength = 12;
    private const int FanoutLength = 256 * 4;
    private const uint LargeOffsetNeeded = 0x8000_0000;

    private static readonly uint PackNames = ChunkTable.Id("PNAM"u8);
    private static readonly uint Fanout = ChunkTable.Id("OIDF"u8);
    private static readonly uint Lookup = ChunkTable.Id("OIDL"u8);
    private static readonly uint Offsets = ChunkTable.Id("OOFF"u8);
    private static readonly uint LargeOffsets = ChunkTable.Id("LOFF"u8);

    private readonly byte[] _data;
    private readonly int _fanoutOffset;
    private readonly int _lookupOffset;
    private readonly int _offsetsOffset;
    private readonly ReadOnlyMemory<byte> _largeOffsets;

    private MultiPackIndex(
        byte[] data,
        IReadOnlyList<string> indexNames,
        int count,
        int fanoutOffset,
        int lookupOffset,
        int offsetsOffset,
        ReadOnlyMemory<byte> largeOffsets
    )
    {
        _data = data;
        IndexNames = indexNames;
        Count = count;
        _fanoutOffset = fanoutOffset;
        _lookupOffset = lookupOffset;
        _offsetsOffset = offsetsOffset;
        _largeOffsets = largeOffsets;
    }

    // File names of the covered packs' .idx files, in the index's (sorted) order.
    public IReadOnlyList<string> IndexNames { get; }

    public int Count { get; }

    // Null when the directory has no multi-pack-index or it is not a usable version-1 SHA-1 file; the
    // per-pack indexes then serve every lookup.
    public static MultiPackIndex? TryRead(string packDirectory)
    {
        ArgumentNullException.ThrowIfNull(packDirectory);

        byte[]? data;
        try
        {
            data = SharedFile.ReadAll(Path.Combine(packDirectory, "multi-pack-index"));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A locked or denied file reads as absent, like every other file the session cannot open.
            return null;
        }
        return data is null ? null : Parse(data);
    }

    internal static MultiPackIndex? Parse(byte[] data)
    {
        if (data.Length < HeaderLength + ObjectId.Length || !data.AsSpan(0, 4).SequenceEqual("MIDX"u8))
            return null;
        // Version 1, SHA-1, and no base layers (a non-zero base count only appears inside a chain).
        if (data[4] != 1 || data[5] != 1 || data[7] != 0)
            return null;
        int chunkCount = data[6];
        var packCount = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(8));

        var chunks = ChunkTable.Read(data, HeaderLength, chunkCount, alignment: 4);
        if (
            chunks is null
            || !chunks.TryGetValue(PackNames, out var names)
            || !chunks.TryGetValue(Fanout, out var fanout)
            || !chunks.TryGetValue(Lookup, out var lookup)
            || !chunks.TryGetValue(Offsets, out var offsets)
            || fanout.Length != FanoutLength
        )
            return null;

        uint previous = 0;
        for (var i = 0; i < 256; i++)
        {
            var value = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(fanout.Offset + i * 4));
            if (value < previous)
                return null;
            previous = value;
        }
        if (previous > int.MaxValue)
            return null;
        var count = (int)previous;
        if ((long)lookup.Length != (long)count * ObjectId.Length || (long)offsets.Length != (long)count * 8)
            return null;

        var indexNames = new List<string>();
        var position = names.Offset;
        var end = names.Offset + names.Length;
        for (var i = 0u; i < packCount; i++)
        {
            var terminator = data.AsSpan(position, end - position).IndexOf((byte)0);
            if (terminator < 0)
                return null;
            var name = Encoding.UTF8.GetString(data, position, terminator);
            if (indexNames.Count > 0 && string.CompareOrdinal(indexNames[^1], name) >= 0)
                return null;
            indexNames.Add(name);
            position += terminator + 1;
        }

        var largeOffsets = chunks.TryGetValue(LargeOffsets, out var large)
            ? data.AsMemory(large.Offset, large.Length)
            : ReadOnlyMemory<byte>.Empty;
        return new MultiPackIndex(data, indexNames, count, fanout.Offset, lookup.Offset, offsets.Offset, largeOffsets);
    }

    // Older writers recorded .pack names; git matches either, so both map to the .idx file name.
    public string IndexName(int pack)
    {
        var name = IndexNames[pack];
        return name.EndsWith(".pack", StringComparison.Ordinal) ? name[..^5] + ".idx" : name;
    }

    public bool TryFind(ReadOnlySpan<byte> id, out int pack, out long offset)
    {
        var first = id[0];
        var low = first == 0 ? 0 : (int)BinaryPrimitives.ReadUInt32BigEndian(_data.AsSpan(_fanoutOffset + (first - 1) * 4));
        var high = (int)BinaryPrimitives.ReadUInt32BigEndian(_data.AsSpan(_fanoutOffset + first * 4)) - 1;
        while (low <= high)
        {
            var middle = low + (high - low) / 2;
            var comparison = _data.AsSpan(_lookupOffset + middle * ObjectId.Length, ObjectId.Length).SequenceCompareTo(id);
            if (comparison == 0)
                return TryReadEntry(middle, out pack, out offset);
            if (comparison < 0)
                low = middle + 1;
            else
                high = middle - 1;
        }

        pack = -1;
        offset = 0;
        return false;
    }

    private bool TryReadEntry(int index, out int pack, out long offset)
    {
        var entry = _data.AsSpan(_offsetsOffset + index * 8, 8);
        var packId = BinaryPrimitives.ReadUInt32BigEndian(entry);
        var offset32 = BinaryPrimitives.ReadUInt32BigEndian(entry[4..]);
        if (packId >= (uint)IndexNames.Count)
            throw new InvalidDataException($"Multi-pack-index entry {index} names pack {packId} of {IndexNames.Count}.");

        pack = (int)packId;
        if (_largeOffsets.Length > 0 && (offset32 & LargeOffsetNeeded) != 0)
        {
            var slot = (int)(offset32 ^ LargeOffsetNeeded);
            if (slot >= _largeOffsets.Length / 8)
                throw new InvalidDataException($"Multi-pack-index entry {index} has a large offset out of range.");
            offset = (long)BinaryPrimitives.ReadUInt64BigEndian(_largeOffsets.Span[(slot * 8)..]);
        }
        else
        {
            offset = offset32;
        }
        return true;
    }
}
