using System.Buffers;
using System.Buffers.Binary;
using Darkraise.Imaging;

namespace Darkraise.IO.Containers;

internal sealed record TiffHeaderRules(
    bool LittleEndian,
    bool BigEndian,
    bool Classic,
    bool BigTiff,
    IReadOnlyList<ushort> ExtraMagics
)
{
    public static TiffHeaderRules Tiff { get; } = new(true, true, true, true, []);

    // A .dcp's TIFF magic is "CR" read little-endian, not the 42 an ordinary TIFF carries. A reader
    // validating 42 rejects every camera profile ever written.
    public static TiffHeaderRules Dcp { get; } = new(true, false, false, false, [0x4352]);
}

// Offsets are relative to the header's base offset. ReadIfd checks only that the IFD lies past the header and its
// entry table fits the source and MaxEntries; values are range-checked when read.
internal sealed partial class TiffReader
{
    private const int EntriesPerCancellationCheck = 4096;

    private readonly IByteSource _source;
    private readonly long _baseOffset;
    private readonly ContainerLimits _limits;
    private readonly AllocationBudget _budget;
    private readonly CancellationToken _cancellationToken;

    // Every IFD offset ReadChain or ReadSubIfds has read, so a sub-IFD pointer never reads one twice.
    private readonly HashSet<long> _visited = [];

    private TiffReader(
        IByteSource source,
        long baseOffset,
        ContainerLimits limits,
        bool littleEndian,
        ushort magic,
        bool bigTiff,
        long firstIfdOffset,
        CancellationToken cancellationToken
    )
    {
        _source = source;
        _baseOffset = baseOffset;
        _limits = limits;
        _budget = new AllocationBudget(limits);
        _cancellationToken = cancellationToken;
        LittleEndian = littleEndian;
        Magic = magic;
        IsBigTiff = bigTiff;
        FirstIfdOffset = firstIfdOffset;
    }

    public bool LittleEndian { get; }

    public ushort Magic { get; }

    public bool IsBigTiff { get; }

    public long FirstIfdOffset { get; }

    public bool LoopDetected { get; private set; }

    private int HeaderSize => IsBigTiff ? 16 : 8;

    public static TiffReader Open(
        IByteSource source,
        long baseOffset,
        ContainerLimits limits,
        TiffHeaderRules rules,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentOutOfRangeException.ThrowIfNegative(baseOffset);
        cancellationToken.ThrowIfCancellationRequested();

        Span<byte> header = stackalloc byte[16];
        int read = source.ReadAt(baseOffset, header);
        if (read < 8)
        {
            throw new MalformedFileException($"TIFF header at {baseOffset} declares 8 bytes, {read} available.");
        }

        bool little;
        if (header[0] == 'I' && header[1] == 'I' && rules.LittleEndian)
        {
            little = true;
        }
        else if (header[0] == 'M' && header[1] == 'M' && rules.BigEndian)
        {
            little = false;
        }
        else
        {
            string mark =
                rules.LittleEndian && rules.BigEndian ? "'II' or 'MM'"
                : rules.LittleEndian ? "little-endian 'II'"
                : "big-endian 'MM'";
            throw new MalformedFileException($"TIFF header missing the {mark} byte order mark at 0.");
        }

        ushort magic = little
            ? BinaryPrimitives.ReadUInt16LittleEndian(header[2..])
            : BinaryPrimitives.ReadUInt16BigEndian(header[2..]);
        bool bigTiff = magic == 43 && rules.BigTiff;
        if (!bigTiff && !(magic == 42 && rules.Classic) && !rules.ExtraMagics.Contains(magic))
        {
            throw new MalformedFileException($"TIFF header magic 0x{magic:X4} at 2 is not {Accepted(rules)}.");
        }

        long first;
        if (bigTiff)
        {
            if (read < 16)
            {
                throw new MalformedFileException($"BigTIFF header at {baseOffset} declares 16 bytes, {read} available.");
            }

            ushort offsetSize = Read16(header[4..], little);
            if (offsetSize != 8)
            {
                throw new MalformedFileException($"BigTIFF offset size {offsetSize} at 4 is not 8.");
            }

            ushort reserved = Read16(header[6..], little);
            if (reserved != 0)
            {
                throw new MalformedFileException($"BigTIFF reserved field {reserved} at 6 is not 0.");
            }

            first = Clamp(Read64(header[8..], little));
        }
        else
        {
            first = Read32(header[4..], little);
        }

        return new TiffReader(source, baseOffset, limits, little, magic, bigTiff, first, cancellationToken);
    }

    public TiffIfd ReadIfd(long offset) => ReadIfd(offset, 0);

    // A loop ends the chain where it closes, keeping the IFDs already read, as libtiff does.
    public IReadOnlyList<TiffIfd> ReadChain()
    {
        var chain = new List<TiffIfd>();
        var seen = new HashSet<long>();
        long offset = FirstIfdOffset;
        while (offset != 0)
        {
            if (!seen.Add(offset))
            {
                LoopDetected = true;
                break;
            }

            if (chain.Count == _limits.MaxChainLength)
            {
                throw new ImageLimitExceededException(
                    $"IFD chain at {offset} reaches {chain.Count + 1} IFDs, over the MaxChainLength cap of {_limits.MaxChainLength}."
                );
            }

            _visited.Add(offset);
            TiffIfd ifd = ReadIfd(offset, 0);
            chain.Add(ifd);
            offset = ifd.NextOffset;
        }

        return chain;
    }

    // Follows each non-zero pointer of a LONG, IFD, LONG8 or IFD8 entry, skipping an offset already read.
    public IReadOnlyList<TiffIfd> ReadSubIfds(TiffEntry entry)
    {
        int depth = entry.Depth + 1;
        if (depth > _limits.MaxNestingDepth)
        {
            throw new ImageLimitExceededException(
                $"sub-IFD pointer tag 0x{entry.Tag:X4} at {entry.EntryOffset} is nested {depth} deep, over the MaxNestingDepth cap of {_limits.MaxNestingDepth}."
            );
        }

        ulong[] pointers = Allocate<ulong>(entry, static type => type is 4 or 13 or 16 or 18, nameof(ReadSubIfds));
        Fill(entry, pointers, DecodeUnsigned);
        var ifds = new List<TiffIfd>();
        foreach (ulong pointer in pointers)
        {
            long offset = Clamp(pointer);
            if (offset != 0 && _visited.Add(offset))
            {
                ifds.Add(ReadIfd(offset, depth));
            }
        }

        return ifds;
    }

    private TiffIfd ReadIfd(long offset, int depth)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        if (offset < HeaderSize)
        {
            throw new MalformedFileException($"IFD at {offset} lies inside the {HeaderSize}-byte header.");
        }

        int countSize = IsBigTiff ? 8 : 2;
        int entrySize = IsBigTiff ? 20 : 12;
        int nextSize = IsBigTiff ? 8 : 4;
        long available = Available(offset);
        if (available < countSize)
        {
            throw new MalformedFileException(
                $"IFD at {offset} declares a {countSize}-byte entry count, {Math.Max(available, 0)} bytes available."
            );
        }

        Span<byte> countField = stackalloc byte[8];
        ReadExactly(offset, countField[..countSize]);
        ulong count = IsBigTiff ? Read64(countField, LittleEndian) : Read16(countField, LittleEndian);
        if (count > (ulong)_limits.MaxEntries)
        {
            throw new ImageLimitExceededException(
                $"IFD at {offset} declares {count} entries, over the MaxEntries cap of {_limits.MaxEntries}."
            );
        }

        long tableBytes = (long)count * entrySize;
        if (tableBytes > available - countSize)
        {
            throw new MalformedFileException(
                $"IFD at {offset} declares {count} entries ({tableBytes} bytes), {available - countSize} bytes available."
            );
        }

        TiffEntry[] entries = _budget.Allocate<TiffEntry>((long)count, "IFD", offset);
        long tableOffset = offset + countSize;
        int chunkEntries = (int)Math.Min((long)count, EntriesPerCancellationCheck);
        byte[] chunk = ArrayPool<byte>.Shared.Rent(Math.Max(chunkEntries * entrySize, 1));
        try
        {
            for (int start = 0; start < entries.Length; start += EntriesPerCancellationCheck)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                int n = Math.Min(EntriesPerCancellationCheck, entries.Length - start);
                Span<byte> raw = chunk.AsSpan(0, n * entrySize);
                ReadExactly(tableOffset + ((long)start * entrySize), raw);
                for (int i = 0; i < n; i++)
                {
                    entries[start + i] = ParseEntry(
                        raw.Slice(i * entrySize, entrySize),
                        tableOffset + ((long)(start + i) * entrySize),
                        depth
                    );
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk);
        }

        long nextField = tableOffset + tableBytes;
        if (Available(nextField) < nextSize)
        {
            return new TiffIfd(offset, entries, 0, true, InputLength);
        }

        Span<byte> next = stackalloc byte[8];
        ReadExactly(nextField, next[..nextSize]);
        long nextOffset = IsBigTiff ? Clamp(Read64(next, LittleEndian)) : Read32(next, LittleEndian);
        return new TiffIfd(offset, entries, nextOffset, false, InputLength);
    }

    private TiffEntry ParseEntry(ReadOnlySpan<byte> raw, long entryOffset, int depth)
    {
        ushort tag = Read16(raw, LittleEndian);
        ushort type = Read16(raw[2..], LittleEndian);
        (ulong count, ulong value) = IsBigTiff
            ? (Read64(raw[4..], LittleEndian), Read64(raw[12..], LittleEndian))
            : ((ulong)Read32(raw[4..], LittleEndian), (ulong)Read32(raw[8..], LittleEndian));
        return new TiffEntry(tag, type, count, value, entryOffset) { IsBigTiff = IsBigTiff, Depth = depth };
    }

    // The bytes the source holds from the header on.
    private long InputLength => _source.Length - _baseOffset;

    // The bytes the source holds from a header-relative offset; negative past its end.
    private long Available(long offset) => InputLength - offset;

    private void ReadExactly(long offset, Span<byte> destination)
    {
        int read = _source.ReadAt(_baseOffset + offset, destination);
        if (read != destination.Length)
        {
            throw new MalformedFileException($"TIFF data at {offset} declares {destination.Length} bytes, {read} available.");
        }
    }

    private static string Accepted(TiffHeaderRules rules)
    {
        var magics = new List<string>();
        if (rules.Classic)
        {
            magics.Add("0x002A");
        }

        if (rules.BigTiff)
        {
            magics.Add("0x002B");
        }

        magics.AddRange(rules.ExtraMagics.Select(m => $"0x{m:X4}"));
        return string.Join(" or ", magics);
    }

    private static long Clamp(ulong value) => value > long.MaxValue ? long.MaxValue : (long)value;

    private static ushort Read16(ReadOnlySpan<byte> bytes, bool little) =>
        little ? BinaryPrimitives.ReadUInt16LittleEndian(bytes) : BinaryPrimitives.ReadUInt16BigEndian(bytes);

    private static uint Read32(ReadOnlySpan<byte> bytes, bool little) =>
        little ? BinaryPrimitives.ReadUInt32LittleEndian(bytes) : BinaryPrimitives.ReadUInt32BigEndian(bytes);

    private static ulong Read64(ReadOnlySpan<byte> bytes, bool little) =>
        little ? BinaryPrimitives.ReadUInt64LittleEndian(bytes) : BinaryPrimitives.ReadUInt64BigEndian(bytes);
}
