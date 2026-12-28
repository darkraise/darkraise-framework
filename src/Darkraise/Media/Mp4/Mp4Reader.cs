using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Media.Mp4;

/// <summary>Reads MP4 and QuickTime files, in one piece and in fragments (ISO/IEC 14496-12).</summary>
internal sealed class Mp4Reader : MediaReader
{
    private const int LargeHeader = 16;

    /// <summary>Where a track is in the file.</summary>
    private sealed class Cursor(uint id, Mp4Samples samples, long start)
    {
        internal uint Id => id;

        internal Mp4Samples Samples => samples;

        /// <summary>What times of the media are later by in the file, by its edit list.</summary>
        internal long Start => start;

        internal long Next { get; set; }

        /// <summary>The samples of the fragment that is read.</summary>
        internal List<Mp4Sample> Fragment { get; set; } = [];

        internal int NextInFragment { get; set; }

        /// <summary>When what comes behind all that was read is decoded.</summary>
        internal long End { get; set; }

        internal Mp4Sample? Peek() =>
            Next < samples.Count ? samples[Next]
            : NextInFragment < Fragment.Count ? Fragment[NextInFragment]
            : null;

        internal void Advance()
        {
            if (Next < samples.Count)
                Next++;
            else
                NextInFragment++;
        }
    }

    private readonly MediaSource _source;
    private readonly Cursor[] _cursors;
    private readonly Mp4Sample?[] _heads;
    private readonly List<(long Offset, long Size)> _fragments;
    private readonly Dictionary<uint, Mp4FragmentDefaults> _defaults;
    private readonly SeekFilter _filter;
    private int _nextFragment;

    private Mp4Reader(
        MediaSource source,
        IReadOnlyList<MediaTrack> tracks,
        TimeSpan? duration,
        Cursor[] cursors,
        List<(long Offset, long Size)> fragments,
        Dictionary<uint, Mp4FragmentDefaults> defaults
    )
        : base(MediaFormat.Mp4, tracks, duration)
    {
        (_source, _cursors, _fragments, _defaults) = (source, cursors, fragments, defaults);
        _filter = new SeekFilter(cursors.Length);
        _heads = [.. cursors.Select(cursor => cursor.Peek())];
    }

    /// <summary>Whether a file begins as one of this format does.</summary>
    internal static bool Is(ReadOnlySpan<byte> start) =>
        start.Length >= 8
        && Encoding.Latin1.GetString(start.Slice(4, 4))
            is "ftyp"
                or "styp"
                or "moov"
                or "mdat"
                or "free"
                or "skip"
                or "wide"
                or "pnot"
                or "sidx"
                or "moof";

    internal static Mp4Reader Open(IByteSource bytes, MediaLimits limits, CancellationToken cancellationToken)
    {
        var source = new MediaSource(bytes, limits);
        (IsoBox? moov, List<(long Offset, long Size)> fragments) = FindParts(source, cancellationToken);
        if (moov is not { } movie)
            throw new MalformedFileException(
                "The MP4 file does not tell what it has: it was not finished, or is only a part of one."
            );
        var file = IsoBmffReader.Open(
            bytes,
            new ContainerLimits(16, int.MaxValue, limits.MaxIndexBytes, limits.MaxIndexBytes, 1 << 20),
            cancellationToken
        );
        IReadOnlyList<IsoBox> parts = file.Children(movie);
        if (parts.Any(part => part.TypeName == "cmov"))
            throw new UnsupportedFormatException("The tables of the QuickTime file are compressed, which is not supported.");
        (uint scale, long length) = ReadMovieHeader(source, parts);
        var tracks = new List<MediaTrack>();
        var cursors = new List<Cursor>();
        foreach (IsoBox trak in parts.Where(part => part.TypeName == "trak"))
        {
            if (tracks.Count == limits.MaxTracks)
                throw new ImageLimitExceededException($"The media file has more than {limits.MaxTracks} tracks.");
            if (ReadTrack(file, source, trak, scale, tracks.Count) is not { } read)
                continue;
            tracks.Add(read.Track);
            cursors.Add(read.Cursor);
        }

        // Of a file in fragments the head tells only how long the first part is.
        if (fragments.Count > 0)
            length = 0;
        var defaults = new Dictionary<uint, Mp4FragmentDefaults>();
        foreach (IsoBox mvex in parts.Where(part => part.TypeName == "mvex"))
        {
            foreach (IsoBox box in file.Children(mvex))
            {
                var reader = new MediaBytes(source.ReadKept(box.PayloadOffset, box.PayloadSize, "a box"), "a box");
                if (box.TypeName == "mehd")
                {
                    length = Math.Max(length, reader.U32() >> 24 == 0 ? reader.U32() : reader.U64());
                }
                else if (box.TypeName == "trex")
                {
                    reader.Skip(4);
                    uint id = reader.U32();
                    reader.Skip(4);
                    defaults[id] = new Mp4FragmentDefaults(reader.U32(), reader.U32(), reader.U32());
                }
            }
        }

        TimeSpan? duration = length > 0 && scale > 0 ? ToTimeSpan(length, scale) : null;
        var result = new Mp4Reader(source, tracks, duration, [.. cursors], fragments, defaults);
        if (duration is not null || fragments.Count == 0)
            return result;
        duration = result.FindEnd();
        return new Mp4Reader(source, tracks, duration, [.. cursors], fragments, defaults);
    }

    private protected override void OnSelected()
    {
        for (int i = 0; i < _heads.Length; i++)
            _heads[i] = IsSelected(i) ? _cursors[i].Peek() : null;
    }

    private protected override bool TryReadNext(out MediaPacket packet, CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int track = FindFirst();
            if (track < 0)
            {
                if (_nextFragment == _fragments.Count)
                {
                    packet = default;
                    return false;
                }

                LoadFragment(_nextFragment++);
                continue;
            }

            Cursor cursor = _cursors[track];
            Mp4Sample sample = _heads[track]!.Value;
            byte[] data = _source.ReadPacket(sample.Offset, sample.Size);
            cursor.Advance();
            _heads[track] = cursor.Peek();
            if (Tracks[track].Codec == MediaCodecs.WebVtt)
            {
                data = ReadCues(data);
                if (data.Length == 0)
                    continue;
            }

            // Between two texts stands one that is empty.
            if (Tracks[track].Codec == MediaCodecs.TimedText && !data.AsSpan().ContainsAnyExcept((byte)0))
                continue;
            long time = sample.DecodeTime + cursor.Start;
            packet = new MediaPacket(track, time + sample.Shift, time, sample.Duration, sample.IsKey, data);
            if (_filter.Passes(packet))
                return true;
        }
    }

    // The texts of the cues in a sample; nothing when it only fills the time between two.
    private static byte[] ReadCues(ReadOnlySpan<byte> sample)
    {
        var text = new List<byte>();
        var boxes = new Mp4Boxes(sample);
        while (boxes.TryRead(out string type, out ReadOnlySpan<byte> cue))
        {
            if (type != "vttc")
                continue;
            var parts = new Mp4Boxes(cue);
            while (parts.TryRead(out string part, out ReadOnlySpan<byte> payload))
            {
                if (part != "payl")
                    continue;
                if (text.Count > 0)
                    text.Add((byte)'\n');
                text.AddRange(payload);
            }
        }

        return [.. text];
    }

    private protected override void SeekTo(int lead, long time, CancellationToken cancellationToken)
    {
        _filter.Clear();
        Cursor cursor = _cursors[lead];
        foreach (Cursor one in _cursors)
            (one.Next, one.Fragment, one.NextInFragment) = (one.Samples.Count, [], 0);
        long wanted = time - cursor.Start;
        int fragment = FindFragment(lead, wanted, cancellationToken);
        long keyTime;
        bool isFirst;
        if (fragment < 0)
        {
            _nextFragment = 0;
            foreach (Cursor one in _cursors)
                (one.Fragment, one.NextInFragment, one.End) = ([], 0, 0);
            if (cursor.Samples.Count == 0)
            {
                OnSelected();
                return;
            }

            long at = cursor.Samples.Find(wanted);
            for (long i = at; i > 0; i--)
            {
                if (i % 4096 == 0)
                    cancellationToken.ThrowIfCancellationRequested();
                Mp4Sample sample = cursor.Samples[i];
                at = i;
                if (sample.IsKey && sample.DecodeTime + sample.Shift <= wanted)
                    break;
                at = i - 1;
            }

            cursor.Next = at;
            isFirst = at == 0;
            keyTime = cursor.Samples[at].DecodeTime + cursor.Samples[at].Shift + cursor.Start;
        }
        else
        {
            _nextFragment = fragment + 1;
            LoadFragment(fragment);
            int at = Math.Max(
                cursor.Fragment.FindLastIndex(sample => sample.IsKey && sample.DecodeTime + sample.Shift <= wanted),
                0
            );
            cursor.NextInFragment = at;
            keyTime =
                cursor.Fragment.Count == 0 ? time : cursor.Fragment[at].DecodeTime + cursor.Fragment[at].Shift + cursor.Start;
            isFirst = fragment == 0 && at == 0 && cursor.Samples.Count == 0;
        }

        MediaTimeBase unit = Tracks[lead].TimeBase;
        for (int i = 0; i < _cursors.Length; i++)
        {
            Cursor other = _cursors[i];
            if (i == lead)
                continue;
            // Sound can begin before the first picture is shown.
            if (isFirst)
            {
                other.Next = 0;
                continue;
            }

            long from = MediaTimeBase.Scale(keyTime, unit, Tracks[i].TimeBase) - other.Start;
            if (fragment < 0 && other.Samples.Count > 0)
            {
                other.Next = other.Samples.Find(from);
                Mp4Sample found = other.Samples[other.Next];
                if (found.DecodeTime + found.Duration <= from && found.DecodeTime < from)
                    other.Next++;
            }

            _filter.Begin(i, from + other.Start, false);
        }

        OnSelected();
    }

    // The last fragment that a time is in, of those with a picture before it that decoding can begin with; -1 when it is before
    // all fragments.
    private int FindFragment(int lead, long wanted, CancellationToken cancellationToken)
    {
        Cursor cursor = _cursors[lead];
        if (_fragments.Count == 0)
            return -1;
        if (
            cursor.Samples.Count > 0
            && cursor.Samples[cursor.Samples.Count - 1] is var last
            && wanted < last.DecodeTime + last.Duration
        )
            return -1;
        foreach (Cursor one in _cursors)
            one.End = 0;
        int best = cursor.Samples.Count > 0 ? -1 : 0;
        var ends = new long[_cursors.Length];
        for (int i = 0; i < _fragments.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            long[] before = [.. _cursors.Select(one => one.End)];
            LoadFragment(i);
            if (cursor.Fragment.Count == 0)
                continue;
            if (cursor.Fragment.Exists(sample => sample.IsKey && sample.DecodeTime + sample.Shift <= wanted))
                (best, ends) = (i, before);
            if (cursor.Fragment[0].DecodeTime > wanted)
                break;
        }

        for (int i = 0; i < _cursors.Length; i++)
            _cursors[i].End = ends[i];
        return best;
    }

    private int FindFirst()
    {
        int best = -1;
        for (int i = 0; i < _heads.Length; i++)
        {
            if (_heads[i] is not { } head)
                continue;
            int order =
                best < 0
                    ? -1
                    : MediaTimeBase.Compare(
                        head.DecodeTime + _cursors[i].Start,
                        Tracks[i].TimeBase,
                        _heads[best]!.Value.DecodeTime + _cursors[best].Start,
                        Tracks[best].TimeBase
                    );
            if (order < 0)
                best = i;
        }

        return best;
    }

    private void LoadFragment(int index)
    {
        (long offset, long size) = _fragments[index];
        foreach (Cursor cursor in _cursors)
            (cursor.Fragment, cursor.NextInFragment) = ([], 0);
        foreach (
            Mp4Fragment.Run run in Mp4Fragment.Read(_source.ReadPacket(offset, size).AsSpan(HeaderOf(offset)), offset, _defaults)
        )
        {
            if (Array.Find(_cursors, cursor => cursor.Id == run.Track) is not { } own)
                continue;
            long start = run.Start ?? own.End;
            foreach (Mp4Sample sample in run.Samples)
                own.Fragment.Add(sample with { DecodeTime = start + sample.DecodeTime });
            if (run.Samples.Count > 0)
                own.End = start + run.Samples[^1].DecodeTime + run.Samples[^1].Duration;
        }

        OnSelected();

        int HeaderOf(long at)
        {
            Span<byte> start = stackalloc byte[4];
            _source.Bytes.ReadAt(at, start);
            return BinaryPrimitives.ReadUInt32BigEndian(start) == 1 ? LargeHeader : LargeHeader / 2;
        }
    }

    // The end of the last fragment, by its own times.
    private TimeSpan? FindEnd()
    {
        LoadFragment(_fragments.Count - 1);
        TimeSpan? end = null;
        for (int i = 0; i < _cursors.Length; i++)
        {
            Cursor cursor = _cursors[i];
            if (cursor.Fragment.Count == 0)
                continue;
            TimeSpan own = Tracks[i].TimeBase.ToTimeSpan(cursor.End + cursor.Start);
            if (end is null || own > end)
                end = own;
        }

        foreach (Cursor cursor in _cursors)
            (cursor.Fragment, cursor.NextInFragment, cursor.End) = ([], 0, 0);
        return end;
    }

    // The boxes that the file is made of. One that is cut off ends the file.
    private static (IsoBox? Movie, List<(long Offset, long Size)> Fragments) FindParts(
        MediaSource source,
        CancellationToken cancellationToken
    )
    {
        const int EntryBytes = 16;
        IsoBox? movie = null;
        var fragments = new List<(long, long)>();
        Span<byte> header = stackalloc byte[LargeHeader];
        for (long at = 0; source.Length - at >= LargeHeader / 2; )
        {
            cancellationToken.ThrowIfCancellationRequested();
            header.Clear();
            source.Bytes.ReadAt(at, header);
            long size = BinaryPrimitives.ReadUInt32BigEndian(header);
            uint type = BinaryPrimitives.ReadUInt32BigEndian(header[4..]);
            int before = LargeHeader / 2;
            if (size == 1)
                (size, before) = (BinaryPrimitives.ReadInt64BigEndian(header[8..]), LargeHeader);
            else if (size == 0)
                size = source.Length - at;
            if (size < before || size > source.Length - at)
                break;
            string name = IsoBmffReader.TypeNameOf(type);
            if (name == "moov")
            {
                movie ??= new IsoBox(type, at, before, size, null);
            }
            else if (name == "moof")
            {
                source.Charge(EntryBytes);
                fragments.Add((at, size));
            }

            at += size;
        }

        return (movie, fragments);
    }

    private static (uint Scale, long Length) ReadMovieHeader(MediaSource source, IReadOnlyList<IsoBox> parts)
    {
        if (parts.FirstOrDefault(part => part.TypeName == "mvhd") is not { Size: > 0 } box)
            return (0, 0);
        var reader = new MediaBytes(
            source.ReadKept(box.PayloadOffset, box.PayloadSize, "the head of the file"),
            "the head of the file"
        );
        bool isLong = reader.U32() >> 24 != 0;
        reader.Skip(isLong ? 16 : 8);
        uint scale = reader.U32();
        return (scale, isLong ? ToLength(reader.I64()) : ToLength(reader.U32()));
    }

    // All ones say that it is not known.
    private static long ToLength(long stored) => stored is < 0 or uint.MaxValue ? 0 : stored;

    private static TimeSpan ToTimeSpan(long length, uint scale) =>
        MediaTimeBase.PerSecond((int)Math.Min(scale, int.MaxValue)).ToTimeSpan(length);

    private static (MediaTrack Track, Cursor Cursor)? ReadTrack(
        IsoBmffReader file,
        MediaSource source,
        IsoBox trak,
        uint movieScale,
        int index
    )
    {
        IsoTrack table = IsoTrack.Read(file, trak);
        if (table.Timescale is 0 or > int.MaxValue)
            throw new MalformedFileException("The media file is damaged: a track has no unit of time.");
        var track = new MediaTrack
        {
            Index = index,
            Id = table.TrackId,
            Kind = table.Handler switch
            {
                "vide" or "pict" => MediaKind.Video,
                "soun" => MediaKind.Audio,
                "text" or "sbtl" or "subt" or "clcp" or "subp" => MediaKind.Text,
                _ => MediaKind.Other,
            },
            Codec = "",
            TimeBase = MediaTimeBase.PerSecond((int)table.Timescale),
            Duration = ToLength((long)Math.Min(table.Duration, long.MaxValue)) is > 0 and var length ? length : null,
        };
        IReadOnlyList<IsoBox> boxes = file.Children(trak);
        IsoBox mdia = boxes.First(box => box.TypeName == "mdia");
        track = AddHeader(source, boxes, track);
        track = track with { Language = FindLanguage(source, file.Children(mdia)), Name = FindName(file, source, boxes) };
        if (table.SampleEntries.Count > 0)
            track = Mp4SampleEntry.Describe(source, table.SampleEntries[0], track);
        Mp4Samples samples = new Mp4TableSamples(table);
        int frame = track.Channels * track.BitsPerSample / 8;
        if (track.Codec.StartsWith("pcm", StringComparison.Ordinal) && frame > 0 && table.SampleCount > 0)
        {
            IsoBox minf = file.Children(mdia).First(box => box.TypeName == "minf"),
                stbl = file.Children(minf).First(box => box.TypeName == "stbl");
            samples = new Mp4PlainSamples(source, file.Children(stbl), table.SampleCount, table.Sample(0).Duration, frame);
        }

        long start = FindStart(source, file, boxes, movieScale, table.Timescale);
        return (track, new Cursor(table.TrackId, samples, start));
    }

    private static MediaTrack AddHeader(MediaSource source, IReadOnlyList<IsoBox> boxes, MediaTrack track)
    {
        const uint Enabled = 1;
        IsoBox box = boxes.First(one => one.TypeName == "tkhd");
        var reader = new MediaBytes(
            source.ReadKept(box.PayloadOffset, box.PayloadSize, "the head of a track"),
            "the head of a track"
        );
        uint head = reader.U32();
        reader.Skip(head >> 24 == 0 ? 36 : 48);
        double across = reader.I32(),
            down = reader.I32();
        int quarters = (int)Math.Round(Math.Atan2(down, across) / (Math.PI / 2));
        return track with { IsDefault = (head & Enabled) != 0, Rotation = (quarters + 4) % 4 * 90 };
    }

    private static string? FindName(IsoBmffReader file, MediaSource source, IReadOnlyList<IsoBox> boxes)
    {
        const int MostBytes = 1 << 12;
        foreach (IsoBox own in boxes.Where(box => box.TypeName == "udta"))
        {
            foreach (IsoBox box in file.Children(own))
            {
                if (box.TypeName == "name" && box.PayloadSize is > 0 and < MostBytes)
                    return Encoding.UTF8.GetString(source.ReadKept(box.PayloadOffset, box.PayloadSize, "a name")).Trim('\0');
            }
        }

        return null;
    }

    private static string? FindLanguage(MediaSource source, IReadOnlyList<IsoBox> media)
    {
        foreach (IsoBox box in media)
        {
            if (box.TypeName == "elng" && box.PayloadSize is > 4 and < 256)
            {
                string tag = Encoding.Latin1.GetString(source.ReadKept(box.PayloadOffset + 4, box.PayloadSize - 4, "a language"));
                return tag.TrimEnd('\0');
            }
        }

        IsoBox head = media.First(box => box.TypeName == "mdhd");
        var reader = new MediaBytes(
            source.ReadKept(head.PayloadOffset, head.PayloadSize, "the head of a track"),
            "the head of a track"
        );
        reader.Skip(reader.U32() >> 24 == 0 ? 16 : 28);
        int packed = reader.U16();
        // Three letters of five bits. QuickTime has small numbers instead, and "und" says that nobody knows.
        const int Smallest = 0x400;
        if (packed < Smallest || packed == 0x7FFF)
            return null;
        string language = new([
            (char)(0x60 + (packed >> 10 & 31)),
            (char)(0x60 + (packed >> 5 & 31)),
            (char)(0x60 + (packed & 31)),
        ]);
        return language == "und" ? null : language;
    }

    // Edit lists say how long nothing is shown first, and where in the media a track begins. What more they can say, such as cuts,
    // is not followed.
    private static long FindStart(
        MediaSource source,
        IsoBmffReader file,
        IReadOnlyList<IsoBox> boxes,
        uint movieScale,
        uint scale
    )
    {
        foreach (IsoBox edits in boxes.Where(box => box.TypeName == "edts"))
        {
            foreach (IsoBox list in file.Children(edits).Where(box => box.TypeName == "elst"))
            {
                var reader = new MediaBytes(
                    source.ReadKept(list.PayloadOffset, list.PayloadSize, "an edit list"),
                    "an edit list"
                );
                bool isLong = reader.U32() >> 24 != 0;
                long empty = 0;
                for (uint count = reader.U32(); count > 0; count--)
                {
                    long length = isLong ? reader.I64() : reader.U32(),
                        from = isLong ? reader.I64() : reader.I32();
                    reader.Skip(4);
                    if (from >= 0)
                        return Math.Max(empty, 0) - from;
                    if (movieScale is > 0 and <= int.MaxValue)
                        empty += MediaTimeBase.Scale(
                            length,
                            MediaTimeBase.PerSecond((int)movieScale),
                            MediaTimeBase.PerSecond((int)scale)
                        );
                }

                return empty;
            }
        }

        return 0;
    }
}
