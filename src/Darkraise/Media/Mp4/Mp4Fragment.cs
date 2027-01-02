using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Media.Mp4;

/// <summary>What the start of a file tells about all fragments of a track (the box <c>trex</c>).</summary>
internal readonly record struct Mp4FragmentDefaults(uint Entry, uint Duration, uint Size, uint Flags);

/// <summary>Reads the samples of a fragment (ISO/IEC 14496-12, 8.8).</summary>
internal static class Mp4Fragment
{
    private const uint NotKey = 0x10000;
    private const int MostSamples = 1 << 20;

    /// <summary>The samples of a track in a fragment.</summary>
    /// <param name="Track">The number of the track.</param>
    /// <param name="Samples">The samples.</param>
    /// <param name="Start">When the first is decoded; null when the fragment does not say, which is then behind the last.</param>
    internal sealed record Run(uint Track, List<Mp4Sample> Samples, long? Start);

    /// <summary>Reads the content of a <c>moof</c> box.</summary>
    /// <param name="content">The content.</param>
    /// <param name="offset">Where the box begins in the file.</param>
    /// <param name="defaults">What is told about each track before.</param>
    internal static List<Run> Read(
        ReadOnlySpan<byte> content,
        long offset,
        IReadOnlyDictionary<uint, Mp4FragmentDefaults> defaults
    )
    {
        var runs = new List<Run>();
        long next = offset;
        int count = 0;
        var boxes = new Mp4Boxes(content);
        while (boxes.TryRead(out string type, out ReadOnlySpan<byte> box))
        {
            if (type == "traf")
                runs.Add(ReadTrack(box, offset, ref next, ref count, defaults));
        }

        return runs;
    }

    private static Run ReadTrack(
        ReadOnlySpan<byte> content,
        long offset,
        ref long next,
        ref int count,
        IReadOnlyDictionary<uint, Mp4FragmentDefaults> defaults
    )
    {
        uint track = 0;
        long? start = null;
        long data = next,
            time = 0;
        var own = new Mp4FragmentDefaults();
        var samples = new List<Mp4Sample>();
        var boxes = new Mp4Boxes(content);
        while (boxes.TryRead(out string type, out ReadOnlySpan<byte> box))
        {
            var reader = new MediaBytes(box, $"the box '{type}'");
            switch (type)
            {
                case "tfhd":
                    uint flags = reader.U32();
                    track = reader.U32();
                    own = defaults.GetValueOrDefault(track);
                    if ((flags & 1) != 0)
                        data = reader.U64();
                    else if ((flags & 0x20000) != 0)
                        data = offset;
                    own = new Mp4FragmentDefaults(
                        (flags & 2) != 0 ? reader.U32() : own.Entry,
                        (flags & 8) != 0 ? reader.U32() : own.Duration,
                        (flags & 0x10) != 0 ? reader.U32() : own.Size,
                        (flags & 0x20) != 0 ? reader.U32() : own.Flags
                    );
                    next = data;
                    break;
                case "tfdt":
                    start = reader.U32() >> 24 == 0 ? reader.U32() : reader.U64();
                    break;
                case "trun":
                    ReadRun(ref reader, own, data, ref next, ref time, ref count, samples);
                    break;
            }
        }

        return new Run(track, samples, start);
    }

    private static void ReadRun(
        ref MediaBytes reader,
        Mp4FragmentDefaults defaults,
        long data,
        ref long next,
        ref long time,
        ref int count,
        List<Mp4Sample> samples
    )
    {
        uint head = reader.U32(),
            left = reader.U32();
        if ((head & 1) != 0)
            next = data + reader.I32();
        uint? firstFlags = (head & 4) != 0 ? reader.U32() : null;
        // Samples of which the run says nothing cost the file nothing.
        long cost = (head & 0xF00) == 0 ? left * 8L : left;
        if (cost > MostSamples - count)
            throw new LimitExceededException("A fragment of the media file has too many samples.");
        count += (int)cost;
        int entry = (int)Math.Clamp(defaults.Entry - 1L, 0, int.MaxValue);
        for (; left > 0; left--)
        {
            uint duration = (head & 0x100) != 0 ? reader.U32() : defaults.Duration,
                size = (head & 0x200) != 0 ? reader.U32() : defaults.Size,
                flags = (head & 0x400) != 0 ? reader.U32() : defaults.Flags;
            long shift = (head & 0x800) != 0 ? reader.I32() : 0;
            flags = firstFlags ?? flags;
            firstFlags = null;
            samples.Add(new Mp4Sample(next, size, time, duration, shift, (flags & NotKey) == 0, entry));
            next += size;
            time += duration;
        }
    }
}

/// <summary>Goes through the boxes in a part of a file that is in memory.</summary>
internal ref struct Mp4Boxes(ReadOnlySpan<byte> content)
{
    private MediaBytes _rest = new(content, "a box");

    internal bool TryRead(out string type, out ReadOnlySpan<byte> box)
    {
        const int Header = 8;
        type = "";
        box = default;
        if (_rest.Remaining < Header)
            return false;
        long size = _rest.U32();
        type = System.Text.Encoding.Latin1.GetString(_rest.Take(4));
        int before = Header;
        if (size == 1)
        {
            size = _rest.U64();
            before += 8;
        }

        if (size < before)
            throw new MalformedFileException("The media file is damaged: a box is smaller than its start.");
        box = _rest.Take(size - before);
        return true;
    }
}
