using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.IO.Containers;

namespace Darkraise.Media.Mp4;

/// <summary>Where a packet is, and when.</summary>
/// <param name="Offset">Where it begins in the file.</param>
/// <param name="Size">How many bytes it has.</param>
/// <param name="DecodeTime">When it is decoded, counted from the start of the track's media.</param>
/// <param name="Duration">How long it lasts.</param>
/// <param name="Shift">How much later it is shown than decoded.</param>
/// <param name="IsKey">Whether decoding can begin with it.</param>
internal readonly record struct Mp4Sample(long Offset, long Size, long DecodeTime, long Duration, long Shift, bool IsKey);

/// <summary>The samples that the tables at the start or the end of the file tell about.</summary>
internal abstract class Mp4Samples
{
    internal abstract long Count { get; }

    internal abstract Mp4Sample this[long index] { get; }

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
internal sealed class Mp4TableSamples(IsoTrack track) : Mp4Samples
{
    internal override long Count => track.SampleCount;

    internal override Mp4Sample this[long index]
    {
        get
        {
            IsoSample one = track.Sample(index);
            return new Mp4Sample(one.Offset, one.Size, one.DecodeTime, one.Duration, one.CompositionOffset, one.IsSync);
        }
    }
}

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
        IsoBox chunks = tables.First(box => box.TypeName is "stco" or "co64"),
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
