using System.Buffers.Binary;
using Darkraise.Imaging;

namespace Darkraise.IO.Containers;

internal readonly record struct IsoSample(
    long Index,
    long Offset,
    long Size,
    long DecodeTime,
    long Duration,
    long CompositionOffset,
    bool IsSync
);

// The sample tables stay in their stored, run-length form; the cumulative arrays beside them (run starts, run start
// times and a size total every 16 samples) take at most twice the stored table bytes, so a track holds at most 3x
// its stored table bytes whatever sample count it declares.
internal sealed class IsoTrack
{
    private const int SizeStride = 16;
    private const int CancellationStride = 4096;

    private readonly CancellationToken _cancellationToken;
    private readonly byte[] _stts;
    private readonly long[] _sttsFirst;
    private readonly long[] _sttsTime;
    private readonly byte[]? _ctts;
    private readonly long[] _cttsFirst;
    private readonly bool _signedComposition;
    private readonly byte[] _stsc;
    private readonly long[] _stscFirst;
    private readonly byte[] _chunks;
    private readonly bool _wideChunks;
    private readonly byte[] _sizes;
    private readonly int _sizeBits;
    private readonly long _uniformSize;
    private readonly long[] _sizeTotals;
    private readonly byte[]? _stss;

    private IsoTrack(IsoBmffReader reader, IsoBox trak)
    {
        _cancellationToken = reader.CancellationToken;
        IReadOnlyList<IsoBox> trakBoxes = reader.Children(trak);
        IsoBox mdia = Required(trakBoxes, "mdia", trak);
        IReadOnlyList<IsoBox> mdiaBoxes = reader.Children(mdia);
        IsoBox minf = Required(mdiaBoxes, "minf", mdia);
        IsoBox stbl = Required(reader.Children(minf), "stbl", minf);
        IReadOnlyList<IsoBox> tables = reader.Children(stbl);

        IsoBox tkhd = Required(trakBoxes, "tkhd", trak);
        byte[] header = reader.ReadPayload(tkhd);
        TrackId = U32(header, header.Length > 0 && header[0] == 1 ? 20 : 12, tkhd);
        IsoBox mdhd = Required(mdiaBoxes, "mdhd", mdia);
        byte[] media = reader.ReadPayload(mdhd);
        bool wideMedia = media.Length > 0 && media[0] == 1;
        Timescale = U32(media, wideMedia ? 20 : 12, mdhd);
        Duration = wideMedia ? U64(media, 24, mdhd) : U32(media, 16, mdhd);
        IsoBox hdlr = Required(mdiaBoxes, "hdlr", mdia);
        Handler = IsoBmffReader.TypeNameOf(U32(reader.ReadPayload(hdlr), 8, hdlr));
        SampleEntries = reader.Children(Required(tables, "stsd", stbl), skipPayloadBytes: 8);

        IsoBox stts = Required(tables, "stts", stbl);
        _stts = reader.ReadPayload(stts);
        int runs = Entries(_stts, 8, stts);
        _sttsFirst = reader.Budget.Allocate<long>(runs + 1, "box 'stts'", stts.Offset);
        _sttsTime = reader.Budget.Allocate<long>(runs + 1, "box 'stts'", stts.Offset);
        for (int r = 0; r < runs; r++)
        {
            ContainerCheckpoints.CheckEntry(ContainerCheckpoints.IsoStts, r, _cancellationToken);
            long count = U32(_stts, 8 + (8 * r), stts);
            _sttsFirst[r + 1] = Saturate((Int128)_sttsFirst[r] + count);
            _sttsTime[r + 1] = Saturate(_sttsTime[r] + ((Int128)count * U32(_stts, 12 + (8 * r), stts)));
        }

        SampleCount = _sttsFirst[runs];

        IsoBox sizes = Optional(tables, "stsz") ?? Required(tables, "stz2", stbl);
        _sizes = reader.ReadPayload(sizes);
        long declared = U32(_sizes, 8, sizes);
        if (sizes.TypeName == "stsz")
        {
            _uniformSize = U32(_sizes, 4, sizes);
            _sizeBits = _uniformSize == 0 ? 32 : 0;
        }
        else
        {
            _sizeBits = _sizes.Length > 7 ? _sizes[7] : 0;
            if (_sizeBits is not (4 or 8 or 16))
            {
                throw new MalformedFileException(
                    $"box 'stz2' at {sizes.Offset} declares {_sizeBits}-bit sizes; only 4, 8 and 16 bits are allowed."
                );
            }
        }

        if (declared != SampleCount)
        {
            throw new MalformedFileException(
                $"box '{sizes.TypeName}' at {sizes.Offset} declares {declared} samples, box 'stts' at {stts.Offset} declares {SampleCount}."
            );
        }

        long sizeBytes = ((declared * _sizeBits) + 7) / 8;
        if (sizeBytes > _sizes.Length - 12)
        {
            throw new MalformedFileException(
                $"box '{sizes.TypeName}' at {sizes.Offset} declares {sizeBytes} bytes of sizes, {_sizes.Length - 12} available."
            );
        }

        _sizeTotals =
            _sizeBits == 0
                ? []
                : reader.Budget.Allocate<long>((declared / SizeStride) + 1, $"box '{sizes.TypeName}'", sizes.Offset);
        for (long k = 0, total = 0; _sizeBits != 0 && k < declared; k++)
        {
            if (k % SizeStride == 0)
            {
                if (k % CancellationStride == 0)
                {
                    _cancellationToken.ThrowIfCancellationRequested();
                }

                _sizeTotals[k / SizeStride] = total;
            }

            total += StoredSize(k);
        }

        IsoBox chunks = Optional(tables, "stco") ?? Required(tables, "co64", stbl);
        _chunks = reader.ReadPayload(chunks);
        _wideChunks = chunks.TypeName == "co64";
        int chunkCount = Entries(_chunks, _wideChunks ? 8 : 4, chunks);

        IsoBox stsc = Required(tables, "stsc", stbl);
        _stsc = reader.ReadPayload(stsc);
        int stscRuns = Entries(_stsc, 12, stsc);
        _stscFirst = reader.Budget.Allocate<long>(stscRuns + 1, "box 'stsc'", stsc.Offset);
        for (int r = 0; r < stscRuns; r++)
        {
            ContainerCheckpoints.CheckEntry(ContainerCheckpoints.IsoStsc, r, _cancellationToken);
            long first = U32(_stsc, 8 + (12 * r), stsc);
            long next = r + 1 < stscRuns ? U32(_stsc, 8 + (12 * (r + 1)), stsc) : chunkCount + 1L;
            if (first < 1 || first > chunkCount || next <= first)
            {
                throw new MalformedFileException(
                    $"box 'stsc' at {stsc.Offset} starts run {r} at chunk {first}, outside the {chunkCount} chunks of box '{chunks.TypeName}'."
                );
            }

            _stscFirst[r + 1] = Saturate(_stscFirst[r] + ((Int128)(next - first) * U32(_stsc, 12 + (12 * r), stsc)));
        }

        if (_stscFirst[stscRuns] < SampleCount)
        {
            throw new MalformedFileException(
                $"box 'stsc' at {stsc.Offset} places {_stscFirst[stscRuns]} samples, box 'stts' at {stts.Offset} declares {SampleCount}."
            );
        }

        _cttsFirst = [];
        if (Optional(tables, "ctts") is { } ctts)
        {
            _ctts = reader.ReadPayload(ctts);
            int cttsRuns = Entries(_ctts, 8, ctts);
            _signedComposition = _ctts[0] == 1;
            _cttsFirst = reader.Budget.Allocate<long>(cttsRuns + 1, "box 'ctts'", ctts.Offset);
            for (int r = 0; r < cttsRuns; r++)
            {
                ContainerCheckpoints.CheckEntry(ContainerCheckpoints.IsoCtts, r, _cancellationToken);
                _cttsFirst[r + 1] = Saturate((Int128)_cttsFirst[r] + U32(_ctts, 8 + (8 * r), ctts));
            }

            long offsets = _cttsFirst[cttsRuns];
            if (offsets > 0 && offsets < SampleCount)
            {
                throw new MalformedFileException(
                    $"box 'ctts' at {ctts.Offset} gives offsets for {offsets} samples, box 'stts' at {stts.Offset} declares {SampleCount}."
                );
            }
        }

        if (Optional(tables, "stss") is { } stss)
        {
            _stss = reader.ReadPayload(stss);
            Entries(_stss, 4, stss);
        }
    }

    public uint TrackId { get; }

    public uint Timescale { get; }

    public ulong Duration { get; }

    public string Handler { get; }

    public IReadOnlyList<IsoBox> SampleEntries { get; }

    public long SampleCount { get; }

    public static IsoTrack Read(IsoBmffReader reader, IsoBox trak)
    {
        ArgumentNullException.ThrowIfNull(reader);
        return new IsoTrack(reader, trak);
    }

    public IsoSample Sample(long index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, SampleCount);

        int run = Run(_sttsFirst, index);
        long delta = Read32(_stts, 12 + (8L * run));
        long time = Saturate(_sttsTime[run] + ((Int128)(index - _sttsFirst[run]) * delta));

        int stscRun = Run(_stscFirst, index);
        long perChunk = Read32(_stsc, 12 + (12L * stscRun));
        long inRun = (index - _stscFirst[stscRun]) / perChunk;
        long chunk = Read32(_stsc, 8 + (12L * stscRun)) - 1 + inRun;
        long chunkFirst = _stscFirst[stscRun] + (inRun * perChunk);
        long chunkOffset = _wideChunks
            ? Saturate(BinaryPrimitives.ReadUInt64BigEndian(_chunks.AsSpan(At(8 + (8 * chunk)))))
            : Read32(_chunks, 8 + (4 * chunk));
        long offset = Saturate((Int128)chunkOffset + SizeTotal(index) - SizeTotal(chunkFirst));

        long composition = 0;
        if (_ctts is not null && index < _cttsFirst[^1])
        {
            long stored = Read32(_ctts, 12 + (8L * Run(_cttsFirst, index)));
            composition = _signedComposition ? (int)stored : stored;
        }

        return new IsoSample(index, offset, SizeOf(index), time, delta, composition, IsSync(index));
    }

    public IEnumerable<IsoSample> Samples()
    {
        for (long i = 0; i < SampleCount; i++)
        {
            if (i % CancellationStride == 0)
            {
                _cancellationToken.ThrowIfCancellationRequested();
            }

            yield return Sample(i);
        }
    }

    // Whether every sample is a sync sample, as Samples().All(s => s.IsSync) says, without a visit per sample where the
    // table decides it: no 'stss' marks every sample, one with fewer entries than samples leaves one out. Otherwise the
    // walk is bounded by the entries the 'stss' payload holds, which the container budget already charged.
    public bool AllSync()
    {
        if (_stss is null)
        {
            return true;
        }

        if (Read32(_stss, 4) < SampleCount)
        {
            return false;
        }

        for (long i = 0; i < SampleCount; i++)
        {
            if (i % CancellationStride == 0)
            {
                _cancellationToken.ThrowIfCancellationRequested();
            }

            if (!IsSync(i))
            {
                return false;
            }
        }

        return true;
    }

    // The last run starting at or before the index; an empty run shares its start with the next one, so it is never chosen.
    private static int Run(long[] firsts, long index)
    {
        int low = 0;
        int high = firsts.Length - 2;
        while (low <= high)
        {
            int mid = low + ((high - low) / 2);
            if (firsts[mid] <= index)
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

    private long SizeOf(long index) => _sizeBits == 0 ? _uniformSize : StoredSize(index);

    private long SizeTotal(long index)
    {
        if (_sizeBits == 0)
        {
            return Saturate((Int128)index * _uniformSize);
        }

        long total = _sizeTotals[index / SizeStride];
        for (long k = index - (index % SizeStride); k < index; k++)
        {
            total += StoredSize(k);
        }

        return total;
    }

    private long StoredSize(long index) =>
        _sizeBits switch
        {
            32 => Read32(_sizes, 12 + (4 * index)),
            16 => BinaryPrimitives.ReadUInt16BigEndian(_sizes.AsSpan(At(12 + (2 * index)))),
            8 => _sizes[At(12 + index)],
            _ => (_sizes[At(12 + (index / 2))] >> (index % 2 == 0 ? 4 : 0)) & 0xF,
        };

    private bool IsSync(long index)
    {
        if (_stss is null)
        {
            return true;
        }

        long number = index + 1;
        int low = 0;
        int high = (int)Read32(_stss, 4) - 1;
        while (low <= high)
        {
            int mid = low + ((high - low) / 2);
            long value = Read32(_stss, 8 + (4L * mid));
            if (value == number)
            {
                return true;
            }

            if (value < number)
            {
                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }

        return false;
    }

    private static IsoBox Required(IReadOnlyList<IsoBox> boxes, string type, IsoBox parent) =>
        Optional(boxes, type)
        ?? throw new MalformedFileException($"box '{parent.TypeName}' at {parent.Offset} holds no '{type}' box.");

    private static IsoBox? Optional(IReadOnlyList<IsoBox> boxes, string type)
    {
        foreach (IsoBox box in boxes)
        {
            if (box.TypeName == type)
            {
                return box;
            }
        }

        return null;
    }

    // The entry count at payload byte 4, checked against the entries that fit after it.
    private static int Entries(byte[] payload, int entryBytes, IsoBox box)
    {
        long count = U32(payload, 4, box);
        long fit = (payload.Length - 8) / entryBytes;
        if (count > fit)
        {
            throw new MalformedFileException(
                $"box '{box.TypeName}' at {box.Offset} declares {count} entries, {fit} fit its {payload.Length}-byte payload."
            );
        }

        return (int)count;
    }

    private static uint U32(byte[] payload, int at, IsoBox box)
    {
        if (payload.Length < at + 4)
        {
            throw new MalformedFileException(
                $"box '{box.TypeName}' at {box.Offset} declares {payload.Length} payload bytes, {at + 4} needed."
            );
        }

        return BinaryPrimitives.ReadUInt32BigEndian(payload.AsSpan(at));
    }

    private static ulong U64(byte[] payload, int at, IsoBox box)
    {
        if (payload.Length < at + 8)
        {
            throw new MalformedFileException(
                $"box '{box.TypeName}' at {box.Offset} declares {payload.Length} payload bytes, {at + 8} needed."
            );
        }

        return BinaryPrimitives.ReadUInt64BigEndian(payload.AsSpan(at));
    }

    // Offsets past the validated entry counts never occur, so these reads need no checks of their own.
    private static long Read32(byte[] table, long at) => BinaryPrimitives.ReadUInt32BigEndian(table.AsSpan(At(at)));

    private static int At(long at) => (int)at;

    private static long Saturate(Int128 value) => value > long.MaxValue ? long.MaxValue : (long)value;

    private static long Saturate(ulong value) => value > long.MaxValue ? long.MaxValue : (long)value;
}
