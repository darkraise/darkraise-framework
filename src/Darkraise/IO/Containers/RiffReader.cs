using System.Buffers.Binary;
using Darkraise.Imaging;

namespace Darkraise.IO.Containers;

internal readonly record struct RiffChunk(uint Id, long DataOffset, long Size)
{
    public string FourCc => RiffReader.FourCcOf(Id);
}

// The RIFF region ends at the declared size or the source's end, whichever comes first. LIST trees are not read.
internal sealed class RiffReader
{
    private const uint Riff = 0x46464952; // "RIFF"
    private const uint Rifx = 0x58464952; // "RIFX"
    private const uint Rf64 = 0x34364652; // "RF64"

    private readonly IByteSource _source;
    private readonly ContainerLimits _limits;
    private readonly AllocationBudget _budget;
    private readonly CancellationToken _cancellationToken;
    private readonly long _regionEnd;

    // The data range of every chunk yielded, by nesting depth and sorted by start, so ChunksIn knows how deep a
    // payload sits. Chunks at one depth never overlap, so the containing chunk is the last one starting at or before.
    private readonly List<(long Start, long End)>[] _yielded;
    private int _yieldedCount;

    private RiffReader(
        IByteSource source,
        ContainerLimits limits,
        uint formType,
        long declaredSize,
        CancellationToken cancellationToken
    )
    {
        _source = source;
        _limits = limits;
        _budget = new AllocationBudget(limits);
        _cancellationToken = cancellationToken;
        _yielded = [.. Enumerable.Range(0, Math.Max(limits.MaxNestingDepth, 0) + 1).Select(_ => new List<(long, long)>())];
        FormType = formType;
        DeclaredSize = declaredSize;
        _regionEnd = Math.Min(8 + declaredSize, source.Length);
        IsTruncated = source.Length < 8 + declaredSize;
    }

    public uint FormType { get; }

    public long DeclaredSize { get; }

    public bool IsTruncated { get; }

    public static RiffReader Open(IByteSource source, ContainerLimits limits, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();
        Span<byte> header = stackalloc byte[12];
        int read = source.ReadAt(0, header);
        uint magic = read >= 4 ? BinaryPrimitives.ReadUInt32LittleEndian(header) : 0;
        if (magic is Rifx or Rf64)
        {
            throw new UnsupportedFormatException($"chunk '{FourCcOf(magic)}' at 0: only little-endian 32-bit RIFF is read.");
        }

        if (magic != Riff)
        {
            throw new MalformedFileException("chunk 'RIFF' at 0 is missing.");
        }

        if (read < 12)
        {
            throw new MalformedFileException($"chunk 'RIFF' at 0 declares a 12-byte header, {read} available.");
        }

        long declared = BinaryPrimitives.ReadUInt32LittleEndian(header[4..]);
        if (declared < 4)
        {
            throw new MalformedFileException($"chunk 'RIFF' at 0 declares {declared} bytes, under its 4-byte form type.");
        }

        return new RiffReader(source, limits, BinaryPrimitives.ReadUInt32LittleEndian(header[8..]), declared, cancellationToken);
    }

    public IEnumerable<RiffChunk> Chunks() => Walk(12, _regionEnd, 0);

    // A chunk list inside a payload, after the payload's own fixed header.
    public IEnumerable<RiffChunk> ChunksIn(long offset, long length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        long end = offset + length;
        if (end > _source.Length)
        {
            throw new MalformedFileException(
                $"chunk list at {offset} declares {length} bytes, {Math.Max(_source.Length - offset, 0)} available."
            );
        }

        int depth = 1;
        for (int parent = _yielded.Length - 1; parent >= 0; parent--)
        {
            List<(long Start, long End)> chunks = _yielded[parent];
            int i = LastStartingAtOrBefore(chunks, offset);
            if (i >= 0 && end <= chunks[i].End)
            {
                depth = parent + 1;
                break;
            }
        }

        if (depth > _limits.MaxNestingDepth)
        {
            throw new ImageLimitExceededException(
                $"chunk list at {offset} is nested {depth} deep, over the MaxNestingDepth cap of {_limits.MaxNestingDepth}."
            );
        }

        return Walk(offset, end, depth);
    }

    public byte[] ReadData(RiffChunk chunk)
    {
        byte[] data = _budget.Allocate<byte>(chunk.Size, $"chunk '{chunk.FourCc}'", chunk.DataOffset - 8);
        ReadExactly(chunk, data);
        return data;
    }

    public int ReadData(RiffChunk chunk, Span<byte> destination)
    {
        int n = (int)Math.Min(chunk.Size, destination.Length);
        ReadExactly(chunk, destination[..n]);
        return n;
    }

    internal static string FourCcOf(uint id) =>
        string.Create(
            4,
            id,
            static (chars, value) =>
            {
                for (int i = 0; i < 4; i++)
                {
                    chars[i] = (char)(byte)(value >> (8 * i));
                }
            }
        );

    // A missing pad byte after the last chunk is tolerated: the walk ends at the region's end either way.
    private IEnumerable<RiffChunk> Walk(long start, long end, int depth)
    {
        long position = start;
        var header = new byte[8];
        while (position < end)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            if (end - position < 8)
            {
                throw new MalformedFileException($"chunk header at {position} declares 8 bytes, {end - position} available.");
            }

            if (_source.ReadAt(position, header) != 8)
            {
                throw new MalformedFileException($"chunk header at {position} declares 8 bytes, fewer available.");
            }

            uint id = BinaryPrimitives.ReadUInt32LittleEndian(header);
            long size = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4));
            long dataOffset = position + 8;
            if (size > end - dataOffset)
            {
                throw new MalformedFileException(
                    $"chunk '{FourCcOf(id)}' at {position} declares {size} bytes, {end - dataOffset} available."
                );
            }

            Record(id, position, dataOffset, size, depth);
            yield return new RiffChunk(id, dataOffset, size);
            position = dataOffset + size + (size & 1);
        }
    }

    // A chunk walked again is not counted again.
    private void Record(uint id, long position, long dataOffset, long size, int depth)
    {
        List<(long Start, long End)> chunks = _yielded[depth];
        int i = LastStartingAtOrBefore(chunks, dataOffset);
        if (i >= 0 && chunks[i].Start == dataOffset)
        {
            return;
        }

        if (_yieldedCount >= _limits.MaxEntries)
        {
            throw new ImageLimitExceededException(
                $"chunk '{FourCcOf(id)}' at {position} would be chunk {_yieldedCount + 1}, over the MaxEntries cap of {_limits.MaxEntries}."
            );
        }

        chunks.Insert(i + 1, (dataOffset, dataOffset + size));
        _yieldedCount++;
    }

    private static int LastStartingAtOrBefore(List<(long Start, long End)> chunks, long offset)
    {
        int low = 0;
        int high = chunks.Count - 1;
        while (low <= high)
        {
            int mid = low + ((high - low) / 2);
            if (chunks[mid].Start <= offset)
            {
                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }

        return high;
    }

    private void ReadExactly(RiffChunk chunk, Span<byte> destination)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        int read = _source.ReadAt(chunk.DataOffset, destination);
        if (read != destination.Length)
        {
            throw new MalformedFileException(
                $"chunk '{chunk.FourCc}' at {chunk.DataOffset - 8} declares {destination.Length} bytes, {read} available."
            );
        }
    }
}
