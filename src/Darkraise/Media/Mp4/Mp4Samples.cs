using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.IO.Containers;

namespace Darkraise.Media.Mp4;

/// <summary>Where a packet is, and when.</summary>
/// <param name="Offset">Where it begins in the file.</param>
/// <param name="Size">How many bytes it has.</param>
/// <param name="DecodeTime">When it is decoded, counted from the start of the track's media.</param>
/// <param name="Duration">
/// How long it lasts. In the file that is how long it is until the next one is decoded; see <see cref="Mp4Samples.Read"/>.
/// </param>
/// <param name="Shift">How much later it is shown than decoded.</param>
/// <param name="IsKey">Whether decoding can begin with it.</param>
/// <param name="Entry">Which of the descriptions of the track is its own.</param>
internal readonly record struct Mp4Sample(
    long Offset,
    long Size,
    long DecodeTime,
    long Duration,
    long Shift,
    bool IsKey,
    int Entry = 0
)
{
    /// <summary>When it is shown, counted from the start of the track's media.</summary>
    internal long Shown => DecodeTime + Shift;

    /// <summary>The shorter of two durations, of which 0 is one that is not known.</summary>
    internal static long ShorterOf(long one, long other) =>
        one <= 0 ? other
        : other <= 0 ? one
        : Math.Min(one, other);
}

/// <summary>The samples that the tables at the start or the end of the file tell about.</summary>
internal abstract class Mp4Samples
{
    internal abstract long Count { get; }

    internal abstract Mp4Sample this[long index] { get; }

    /// <summary>A sample that lasts until the next one is shown, and not until the next one is decoded.</summary>
    internal virtual Mp4Sample Read(long index) => this[index];

    /// <summary>The last sample at or before one that decoding can begin with; the first when there is none.</summary>
    internal virtual long FindKey(long index) => index;

    /// <summary>By how much samples are at most shown before they are decoded.</summary>
    internal virtual long Early => 0;

    /// <summary>The last sample that is decoded at or before a time; the first when all are later.</summary>
    internal long Find(long time)
    {
        long low = 0,
            high = Count - 1;
        while (low < high)
        {
            long middle = (low + high + 1) / 2;
            if (this[middle].DecodeTime <= time)
                low = middle;
            else
                high = middle - 1;
        }

        return low;
    }
}

/// <summary>Samples that the tables tell one by one.</summary>
internal sealed class Mp4TableSamples : Mp4Samples
{
    private const int TableHead = 8;

    // How far from a picture the one can be decoded that is shown next; pictures of two fields may have two samples.
    private const int Reach = 2 * DecodeTimes.MostDepth;

    private readonly IsoTrack _track;
    private readonly byte[]? _keys;

    // The first sample of each run that has another description than the one before.
    private readonly List<(long First, int Entry)> _entries = [(0, 0)];

    // Of a track whose pictures are decoded in another order than they are shown: when some of them are shown, each at the place
    // that its number has among these.
    private readonly (long Index, long Time)[] _shown = [];
    private readonly Mp4Edit _edit;

    /// <param name="track">The tables.</param>
    /// <param name="source">The file.</param>
    /// <param name="tables">The boxes in the <c>stbl</c> box.</param>
    /// <param name="edit">What the edit list tells.</param>
    internal Mp4TableSamples(IsoTrack track, MediaSource source, IReadOnlyList<IsoBox> tables, Mp4Edit edit)
    {
        (_track, _edit) = (track, edit);
        if (track.SampleCount == 0)
            return;
        if (tables.FirstOrDefault(box => box.TypeName == "stss") is { PayloadSize: >= TableHead } keys)
            _keys = source.ReadKept(keys.PayloadOffset, keys.PayloadSize, "the table of key pictures");
        if (tables.FirstOrDefault(box => box.TypeName == "ctts") is { PayloadSize: >= TableHead } shifts)
        {
            byte[] table = source.ReadKept(shifts.PayloadOffset, shifts.PayloadSize, "a table of times");
            bool isReordered = false;
            for (int at = TableHead + 4; at + 4 <= table.Length; at += 8)
            {
                Early = Math.Max(Early, -(long)BinaryPrimitives.ReadInt32BigEndian(table.AsSpan(at)));
                isReordered |= !table.AsSpan(at, 4).SequenceEqual(table.AsSpan(TableHead + 4, 4));
            }

            if (isReordered)
            {
                _shown = new (long, long)[4 * Reach];
                Array.Fill(_shown, (-1, 0));
            }
        }

        if (track.SampleEntries.Count > 1)
            ReadEntries(source, tables.First(box => box.TypeName == "stsc"));
    }

    internal override long Count => _track.SampleCount;

    internal override long Early { get; }

    internal override long FindKey(long index)
    {
        if (_keys is null)
            return index;
        int low = 0,
            high = (int)Math.Min(BinaryPrimitives.ReadUInt32BigEndian(_keys.AsSpan(4)), (_keys.Length - TableHead) / 4);
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (KeyAt(middle) <= index)
                low = middle + 1;
            else
                high = middle;
        }

        return low == 0 ? 0 : Math.Clamp(KeyAt(low - 1), 0, index);

        long KeyAt(int at) => BinaryPrimitives.ReadUInt32BigEndian(_keys.AsSpan(TableHead + 4 * at)) - 1L;
    }

    private void ReadEntries(MediaSource source, IsoBox box)
    {
        var reader = new MediaBytes(
            source.ReadKept(box.PayloadOffset, box.PayloadSize, "the table of chunks"),
            "the table of chunks"
        );
        reader.Skip(4);
        long first = 0,
            lastChunk = 1,
            each = 0;
        for (uint left = reader.U32(); left > 0 && reader.Remaining >= 12; left--)
        {
            long chunk = reader.U32();
            first += Math.Max(chunk - lastChunk, 0) * each;
            (lastChunk, each) = (chunk, reader.U32());
            int entry = (int)Math.Clamp(reader.U32() - 1L, 0, int.MaxValue);
            if (first < 0 || first >= Count)
                break;
            if (entry != _entries[^1].Entry)
                _entries.Add((first, entry));
        }
    }

    private int EntryOf(long index)
    {
        int low = 0,
            high = _entries.Count - 1;
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (_entries[middle].First <= index)
                low = middle;
            else
                high = middle - 1;
        }

        return _entries[low].Entry;
    }

    internal override Mp4Sample this[long index]
    {
        get
        {
            IsoSample one = _track.Sample(index);
            // QuickTime has signed ones also where ISO/IEC 14496-12 has none.
            int shift = (int)one.CompositionOffset;
            return new Mp4Sample(one.Offset, one.Size, one.DecodeTime, one.Duration, shift, one.IsSync, EntryOf(index));
        }
    }

    internal override Mp4Sample Read(long index)
    {
        Mp4Sample sample = this[index];
        if (_shown.Length == 0)
            return sample;
        long next = long.MaxValue;
        for (long i = Math.Max(index - Reach, 0); i <= Math.Min(index + Reach, Count - 1); i++)
        {
            ref (long Index, long Time) near = ref _shown[i % _shown.Length];
            if (near.Index != i)
                near = (i, this[i].Shown);
            if (near.Time > sample.Shown)
                next = Math.Min(next, near.Time);
        }

        if (next < long.MaxValue)
            return sample with { Duration = next - sample.Shown };
        // Of the picture that is shown last the tables do not tell it when others are decoded behind it. The next one can be decoded
        // on the other side of a pause, but then the last of them does not last over it.
        long lasts = Mp4Sample.ShorterOf(sample.Duration, this[Count - 1].Duration);
        // An edit list knows it, though in a coarse unit.
        if (_edit.End - sample.Shown is > 0 and var told && Math.Abs(told - lasts) > _edit.Error)
            lasts = told;
        return sample with { Duration = lasts };
    }
}

/// <summary>What an edit list tells of a track, in the unit of its media.</summary>
/// <param name="Start">What its times are later by in the file.</param>
/// <param name="End">When the last picture has been shown; null when the list does not say.</param>
/// <param name="Error">How much that is rounded.</param>
internal readonly record struct Mp4Edit(long Start, long? End, long Error);

/// <summary>
/// Uncompressed sound, of which the tables tell each moment: here a packet has many. The size that they tell is not that of a
/// moment in files of QuickTime, so it is not looked at.
/// </summary>
internal sealed class Mp4PlainSamples : Mp4Samples
{
    private const int MostInPacket = 1024;

    private readonly long _frames;
    private readonly long _duration;
    private readonly int _frameSize;
    private readonly byte[] _chunks;
    private readonly bool _isWide;

    // For each run of chunks with as many moments in each: the first chunk, the moments in one, and what is before the run.
    private readonly (long Chunk, long Frames, long FramesBefore, long PacketsBefore)[] _runs;

    /// <param name="source">The file.</param>
    /// <param name="tables">The boxes in the <c>stbl</c> box.</param>
    /// <param name="frames">How many moments there are.</param>
    /// <param name="duration">How long each lasts.</param>
    /// <param name="frameSize">How many bytes each has.</param>
    internal Mp4PlainSamples(MediaSource source, IReadOnlyList<IsoBox> tables, long frames, long duration, int frameSize)
    {
        (_frames, _duration, _frameSize) = (frames, duration, frameSize);
        string kind = tables.Any(box => box.TypeName == "stco") ? "stco" : "co64";
        IsoBox chunks = tables.First(box => box.TypeName == kind),
            runs = tables.First(box => box.TypeName == "stsc");
        _isWide = chunks.TypeName == "co64";
        _chunks = source.ReadKept(chunks.PayloadOffset + 8, chunks.PayloadSize - 8, "the table of chunks");
        long chunkCount = _chunks.Length / (_isWide ? 8 : 4);
        var reader = new MediaBytes(
            source.ReadKept(runs.PayloadOffset, runs.PayloadSize, "the table of chunks"),
            "the table of chunks"
        );
        reader.Skip(4);
        uint count = reader.U32();
        if (count > reader.Remaining / 12)
            throw new MalformedFileException("The media file is damaged: a table of chunks is not whole.");
        source.Charge(32L * count);
        _runs = new (long, long, long, long)[count];
        long before = 0,
            packets = 0;
        for (int i = 0; i < _runs.Length; i++)
        {
            long chunk = reader.U32() - 1L,
                each = reader.U32();
            reader.Skip(4);
            if (i > 0)
            {
                (long lastChunk, long lastFrames, _, _) = _runs[i - 1];
                before = checked(before + (chunk - lastChunk) * lastFrames);
                packets = checked(packets + (chunk - lastChunk) * PacketsIn(lastFrames));
            }

            _runs[i] = (chunk, each, before, packets);
        }

        if (_runs.Length > 0)
        {
            (long chunk, long each, long framesBefore, long packetsBefore) = _runs[^1];
            _frames = Math.Min(_frames, framesBefore + (chunkCount - chunk) * each);
        }
        else
        {
            _frames = 0;
        }

        Count = _frames == 0 ? 0 : IndexOf(_frames - 1) + 1;
    }

    internal override long Count { get; }

    internal override Mp4Sample this[long index]
    {
        get
        {
            (long chunk, long each, long framesBefore, long packetsBefore) = _runs[Find(run => run.PacketsBefore, index)];
            long inRun = (index - packetsBefore) / PacketsIn(each),
                first = (index - packetsBefore) % PacketsIn(each) * MostInPacket,
                before = framesBefore + inRun * each + first,
                frames = Math.Min(Math.Min(each - first, MostInPacket), _frames - before);
            int at = (int)(chunk + inRun);
            long offset = _isWide
                ? BinaryPrimitives.ReadInt64BigEndian(_chunks.AsSpan(8 * at))
                : BinaryPrimitives.ReadUInt32BigEndian(_chunks.AsSpan(4 * at));
            return new Mp4Sample(
                offset + first * _frameSize,
                frames * _frameSize,
                before * _duration,
                frames * _duration,
                0,
                true
            );
        }
    }

    private static long PacketsIn(long frames) => (frames + MostInPacket - 1) / MostInPacket;

    private long IndexOf(long frame)
    {
        (_, long each, long framesBefore, long packetsBefore) = _runs[Find(run => run.FramesBefore, frame)];
        return packetsBefore + (frame - framesBefore) / each * PacketsIn(each) + (frame - framesBefore) % each / MostInPacket;
    }

    // The last run that begins at or before something; an empty one begins where the next does.
    private int Find(Func<(long Chunk, long Frames, long FramesBefore, long PacketsBefore), long> start, long value)
    {
        int low = 0,
            high = _runs.Length - 1;
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (start(_runs[middle]) <= value)
                low = middle;
            else
                high = middle - 1;
        }

        return low;
    }
}
