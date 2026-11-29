using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Darkraise.Git.Objects;

internal sealed class PackIndex
{
    private const int FanoutOffset = 8;
    private const int NamesOffset = FanoutOffset + 256 * 4;
    private const int TrailerLength = 2 * ObjectId.Length;
    private static ReadOnlySpan<byte> Magic => [0xFF, 0x74, 0x4F, 0x63];

    private readonly byte[] _data;
    private readonly int _crcOffset;
    private readonly int _offsetsOffset;
    private readonly int _largeOffsetsOffset;
    private readonly int _largeOffsetCount;
    private long[]? _sortedOffsets;
    private readonly Lazy<PackReverseIndex?> _reverseIndex;
    private volatile bool _reverseIndexRequested;

    private PackIndex(byte[] data, int count, int largeOffsetCount, string? reverseIndexPath)
    {
        _data = data;
        Count = count;
        _crcOffset = NamesOffset + count * ObjectId.Length;
        _offsetsOffset = _crcOffset + count * 4;
        _largeOffsetsOffset = _offsetsOffset + count * 4;
        _largeOffsetCount = largeOffsetCount;
        _reverseIndex = new Lazy<PackReverseIndex?>(() =>
            reverseIndexPath is null ? null : PackReverseIndex.TryRead(reverseIndexPath, this)
        );
    }

    public int Count { get; }

    // True when git's .rev file for this pack exists and is valid; it is read on first use.
    public bool HasReverseIndex => _reverseIndex.Value is not null;

    internal bool IsReverseIndexLoaded => _reverseIndex.IsValueCreated;

    // An ObjectDatabase shares one index across sessions, so a request from one session's batch serves them all.
    internal bool ReverseIndexRequested => _reverseIndexRequested;

    internal void RequestReverseIndex() => _reverseIndexRequested = true;

    internal bool HasSortedOffsetsForTest => _sortedOffsets is not null;

    public int LargeOffsetCount
    {
        get
        {
            var large = 0;
            for (var i = 0; i < Count; i++)
            {
                if ((RawOffset(i) & 0x8000_0000) != 0)
                    large++;
            }
            return large;
        }
    }

    public ReadOnlySpan<byte> PackChecksum => _data.AsSpan(_data.Length - TrailerLength, ObjectId.Length);

    public static PackIndex Read(string path)
    {
        using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete,
            bufferSize: 1
        );
        if (stream.Length > Array.MaxLength)
            throw new InvalidDataException($"Pack index '{path}' is too large.");
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        return Parse(data, path, Path.ChangeExtension(path, ".rev"));
    }

    public static PackIndex Parse(byte[] data, string path) => Parse(data, path, reverseIndexPath: null);

    internal static PackIndex Parse(byte[] data, string path, string? reverseIndexPath)
    {
        ArgumentNullException.ThrowIfNull(data);

        if (data.Length < NamesOffset + TrailerLength || !data.AsSpan(0, 4).SequenceEqual(Magic))
            throw new InvalidDataException($"'{path}' is not a version 2 pack index.");
        var version = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(4));
        if (version != 2)
            throw new InvalidDataException($"Pack index '{path}' has unsupported version {version}.");

        uint previous = 0;
        for (var i = 0; i < 256; i++)
        {
            var value = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(FanoutOffset + i * 4));
            if (value < previous)
                throw new InvalidDataException($"Pack index '{path}' has a decreasing fanout table.");
            previous = value;
        }

        // Each object costs 20 bytes of name, 4 of CRC and 4 of offset; whatever is left before the trailer
        // must be whole 8-byte large offsets.
        var count = (long)previous;
        var fixedLength = NamesOffset + count * 28 + TrailerLength;
        if (fixedLength > data.Length || (data.Length - fixedLength) % 8 != 0)
            throw new InvalidDataException($"Pack index '{path}' has the wrong length for {count} objects.");

        // The last 20 bytes are the SHA-1 of everything before them.
        Span<byte> checksum = stackalloc byte[ObjectId.Length];
        using var sha1 = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        sha1.AppendData(data.AsSpan(0, data.Length - ObjectId.Length));
        sha1.GetHashAndReset(checksum);
        if (!checksum.SequenceEqual(data.AsSpan(data.Length - ObjectId.Length)))
            throw new InvalidDataException($"Pack index '{path}' fails its checksum.");

        var index = new PackIndex(data, (int)count, (int)((data.Length - fixedLength) / 8), reverseIndexPath);
        for (var i = 0; i < index.Count; i++)
        {
            var name = index.Name(i);
            if (i > 0 && index.Name(i - 1).SequenceCompareTo(name) >= 0)
                throw new InvalidDataException($"Pack index '{path}' lists object ids out of order.");
            var bucketStart = name[0] == 0 ? 0 : index.Fanout(name[0] - 1);
            if (i < bucketStart || i >= index.Fanout(name[0]))
                throw new InvalidDataException($"Pack index '{path}' has a fanout table that disagrees with its ids.");

            var raw = index.RawOffset(i);
            if ((raw & 0x8000_0000) != 0 && (raw & 0x7FFF_FFFF) >= index._largeOffsetCount)
                throw new InvalidDataException($"Pack index '{path}' points past its large offset table.");
        }
        return index;
    }

    public bool TryFindOffset(ReadOnlySpan<byte> id, out long offset)
    {
        var first = id[0];
        var low = first == 0 ? 0 : (int)Fanout(first - 1);
        var high = (int)Fanout(first);
        while (low < high)
        {
            var middle = (low + high) >>> 1;
            var comparison = Name(middle).SequenceCompareTo(id);
            if (comparison == 0)
            {
                offset = OffsetAt(middle);
                return true;
            }
            if (comparison < 0)
                low = middle + 1;
            else
                high = middle;
        }

        offset = 0;
        return false;
    }

    // The offset after the entry at offset: the next entry's, or dataEnd for the last. False when offset is not an
    // entry this index lists, or when that end is not past offset. With git's .rev file the next entry is a binary
    // search over pack order away; without one the sorted offsets are built once and published atomically, because an
    // ObjectDatabase shares one index across sessions.
    public bool TryGetEntryEnd(long offset, long dataEnd, out long end)
    {
        if (_reverseIndex.Value is { } reverse)
            return TryGetEntryEnd(reverse, offset, dataEnd, out end);

        var sorted = _sortedOffsets;
        if (sorted is null)
        {
            var built = new long[Count];
            for (var i = 0; i < Count; i++)
                built[i] = OffsetAt(i);
            Array.Sort(built);
            sorted = Interlocked.CompareExchange(ref _sortedOffsets, built, null) ?? built;
        }

        var position = Array.BinarySearch(sorted, offset);
        if (position < 0)
        {
            end = 0;
            return false;
        }
        return IsEntryEnd(position + 1 < sorted.Length ? sorted[position + 1] : dataEnd, offset, out end);
    }

    private bool TryGetEntryEnd(PackReverseIndex reverse, long offset, long dataEnd, out long end)
    {
        var low = 0;
        var high = Count;
        while (low < high)
        {
            var middle = (low + high) >>> 1;
            var found = OffsetAt(reverse.Position(middle));
            if (found == offset)
                return IsEntryEnd(middle + 1 < Count ? OffsetAt(reverse.Position(middle + 1)) : dataEnd, offset, out end);
            if (found < offset)
                low = middle + 1;
            else
                high = middle;
        }

        end = 0;
        return false;
    }

    private static bool IsEntryEnd(long candidate, long offset, out long end)
    {
        end = candidate > offset ? candidate : 0;
        return candidate > offset;
    }

    public ReadOnlySpan<byte> Name(int index) => _data.AsSpan(NamesOffset + index * ObjectId.Length, ObjectId.Length);

    public uint CrcAt(int index) => BinaryPrimitives.ReadUInt32BigEndian(_data.AsSpan(_crcOffset + index * 4));

    public long OffsetAt(int index)
    {
        var raw = RawOffset(index);
        if ((raw & 0x8000_0000) == 0)
            return raw;

        var large = BinaryPrimitives.ReadUInt64BigEndian(_data.AsSpan(_largeOffsetsOffset + (int)(raw & 0x7FFF_FFFF) * 8));
        if (large > long.MaxValue)
            throw new InvalidDataException($"Pack offset {large} is out of range.");
        return (long)large;
    }

    private uint Fanout(int index) => BinaryPrimitives.ReadUInt32BigEndian(_data.AsSpan(FanoutOffset + index * 4));

    private uint RawOffset(int index) => BinaryPrimitives.ReadUInt32BigEndian(_data.AsSpan(_offsetsOffset + index * 4));
}
