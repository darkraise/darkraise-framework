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
    private sealed class Cursor(uint id, Mp4Samples samples, long start, ReadOnlyMemory<byte>?[] descriptions)
    {
        internal uint Id => id;

        internal Mp4Samples Samples => samples;

        /// <summary>What times of the media are later by in the file, by its edit list.</summary>
        internal long Start => start;

        /// <summary>What a decoder needs, for each description of the track; null for one of another codec.</summary>
        internal ReadOnlyMemory<byte>?[] Descriptions => descriptions;

        /// <summary>What a decoder was told last.</summary>
        internal ReadOnlyMemory<byte> Told { get; set; } = descriptions.Length > 0 ? descriptions[0] ?? default : default;

        /// <summary>How much earlier than the file says packets are decoded, so that none is shown before.</summary>
        internal long Early { get; set; } = samples.Early;

        internal long LastDecoded { get; set; } = long.MinValue;

        internal long Next { get; set; }

        /// <summary>The samples of the fragment that is read.</summary>
        internal List<Mp4Sample> Fragment { get; set; } = [];

        internal int NextInFragment { get; set; }

        /// <summary>When what comes behind all that was read is decoded.</summary>
        internal long End { get; set; }

        internal Mp4Sample? Peek() =>
            Next < samples.Count ? samples.Read(Next)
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

    // Where the track begins by which was sought, when what belongs to it in others is in fragments before.
    private (int Track, int Fragment, int Index) _lead = (-1, -1, 0);
    private long _loaded;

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
            if (ReadTrack(file, source, trak, (scale, length), tracks.Count) is not { } read)
                continue;
            tracks.Add(read.Track);
            cursors.Add(read.Cursor);
        }

        // Of a file in fragments the head tells only how long the first part is.
        if (fragments.Count > 0)
        {
            length = 0;
            for (int i = 0; i < tracks.Count; i++)
                tracks[i] = tracks[i] with { Duration = null };
        }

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
                    defaults[id] = new Mp4FragmentDefaults(reader.U32(), reader.U32(), reader.U32(), reader.U32());
                }
            }
        }

        TimeSpan? duration = length > 0 && scale > 0 ? ToTimeSpan(length, scale) : null;
        var result = new Mp4Reader(source, tracks, duration, [.. cursors], fragments, defaults);
        if (fragments.Count > 0)
            result.FindEarliest();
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
            cursor.Advance();
            _heads[track] = cursor.Peek();
            // What has another codec than the start of the track is left out.
            if (sample.Entry < cursor.Descriptions.Length && cursor.Descriptions[sample.Entry] is null)
                continue;
            byte[] data = _source.ReadPacket(sample.Offset, sample.Size);
            if (Tracks[track].Codec == MediaCodecs.WebVtt)
            {
                data = ReadCues(data);
                if (data.Length == 0)
                    continue;
            }

            // Between two texts stands one that is empty.
            if (Tracks[track].Codec == MediaCodecs.TimedText && !data.AsSpan().ContainsAnyExcept((byte)0))
                continue;
            long shown = sample.DecodeTime + cursor.Start + sample.Shift,
                decoded = Math.Min(Math.Max(sample.DecodeTime + cursor.Start - cursor.Early, cursor.LastDecoded), shown);
            cursor.LastDecoded = decoded;
            packet = new MediaPacket(track, shown, decoded, sample.Duration, sample.IsKey, data);
            if (!_filter.Passes(packet))
                continue;
            if (
                sample.Entry < cursor.Descriptions.Length
                && cursor.Descriptions[sample.Entry] is { } needed
                && !needed.Span.SequenceEqual(cursor.Told.Span)
            )
            {
                cursor.Told = needed;
                packet = packet with { CodecData = needed };
            }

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
        (_lead, _loaded) = ((-1, -1, 0), 0);
        foreach (Cursor one in _cursors)
            (one.Next, one.Fragment, one.NextInFragment, one.LastDecoded) = (one.Samples.Count, [], 0, long.MinValue);
        long wanted = time - cursor.Start;
        int fragment = FindFragment(lead, wanted, out List<Place> places, cancellationToken);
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

            const int MostSteps = 1 << 16;
            long at = cursor.Samples.Find(wanted + cursor.Early);
            for (int steps = 0; at > 0; steps++)
            {
                at = cursor.Samples.FindKey(at);
                if (steps == MostSteps || at == 0 || cursor.Samples[at] is var key && key.DecodeTime + key.Shift <= wanted)
                    break;
                at--;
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
            GoBack(lead, fragment, at, keyTime, places);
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

    /// <summary>A fragment: where each track was before it, and when its own samples begin, if it has some.</summary>
    private readonly record struct Place(int Fragment, long[] Ends, long?[] Starts);

    // The last fragment that a time is in, of those with a picture before it that decoding can begin with; -1 when it is before
    // all fragments. The places are it and some that stand before it.
    private int FindFragment(int lead, long wanted, out List<Place> places, CancellationToken cancellationToken)
    {
        const int MostPlaces = 256;
        Cursor cursor = _cursors[lead];
        places = [];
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
        int best = cursor.Samples.Count > 0 ? -1 : 0,
            most = Math.Min(4 * _cursors.Length, MostPlaces);
        var recent = new Queue<Place>();
        for (int i = 0; i < _fragments.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            long[] before = [.. _cursors.Select(one => one.End)];
            LoadFragment(i);
            if (recent.Count == most)
                recent.Dequeue();
            recent.Enqueue(new Place(i, before, [.. _cursors.Select(StartOf)]));
            if (cursor.Fragment.Count == 0)
                continue;
            if (cursor.Fragment.Exists(sample => sample.IsKey && sample.DecodeTime + sample.Shift <= wanted) || i == best)
                (best, places) = (i, [.. recent]);
            if (cursor.Fragment[0].DecodeTime - cursor.Early > wanted)
                break;
        }

        for (int i = 0; i < _cursors.Length; i++)
            _cursors[i].End = places.Count > 0 ? places[^1].Ends[i] : 0;
        return best;

        static long? StartOf(Cursor one) => one.Fragment.Count > 0 ? one.Fragment[0].DecodeTime : null;
    }

    // Tracks can have fragments of their own, so what belongs to a picture can stand before the fragment that has it.
    private void GoBack(int lead, int fragment, int index, long keyTime, List<Place> places)
    {
        int first = places.Count - 1;
        for (int i = 0; i < _cursors.Length; i++)
        {
            if (i == lead || !IsSelected(i))
                continue;
            long from = MediaTimeBase.Scale(keyTime, Tracks[lead].TimeBase, Tracks[i].TimeBase) - _cursors[i].Start;
            int own = places.FindLastIndex(place => place.Starts[i] <= from);
            if (own >= 0)
                first = Math.Min(first, own);
        }

        if (first < 0 || first == places.Count - 1)
            return;
        _lead = (lead, fragment, index);
        for (int i = 0; i < _cursors.Length; i++)
            _cursors[i].End = places[first].Ends[i];
        _nextFragment = places[first].Fragment + 1;
        LoadFragment(places[first].Fragment);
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
        const int MostEmpty = 1 << 20;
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
            // Some bytes can tell of a million samples, but not again and again.
            _loaded += run.Samples.Count;
            if (_loaded > _source.Length + MostEmpty)
                throw new MalformedFileException("The media file is damaged: it tells of more samples than it can have.");
        }

        foreach (Cursor cursor in _cursors)
            TellShown(cursor.Fragment);
        if (index <= _lead.Fragment)
        {
            Cursor lead = _cursors[_lead.Track];
            lead.NextInFragment = index < _lead.Fragment ? lead.Fragment.Count : _lead.Index;
        }

        OnSelected();

        int HeaderOf(long at)
        {
            Span<byte> start = stackalloc byte[4];
            _source.Bytes.ReadAt(at, start);
            return BinaryPrimitives.ReadUInt32BigEndian(start) == 1 ? LargeHeader : LargeHeader / 2;
        }
    }

    // A picture lasts until the next one is shown, and not until the next one is decoded, when the order of these differs. The next
    // one may stand in another fragment, so that none becomes longer here.
    private static void TellShown(List<Mp4Sample> samples)
    {
        if (samples.TrueForAll(sample => sample.Shift == samples[0].Shift))
            return;
        long last = samples[^1].Duration,
            next = long.MaxValue;
        int[] order = [.. Enumerable.Range(0, samples.Count).OrderByDescending(i => samples[i].Shown)];
        for (int i = 0; i < order.Length; i++)
        {
            Mp4Sample sample = samples[order[i]];
            if (i > 0 && samples[order[i - 1]].Shown is var later && later > sample.Shown)
                next = later;
            samples[order[i]] = sample with
            {
                Duration = Mp4Sample.ShorterOf(sample.Duration, next < long.MaxValue ? next - sample.Shown : last),
            };
        }
    }

    // How much earlier than the file says packets of fragments have to be decoded, as far as the first tells it.
    private void FindEarliest()
    {
        LoadFragment(0);
        foreach (Cursor cursor in _cursors)
        {
            if (cursor.Fragment.Count > 0)
                cursor.Early = Math.Max(cursor.Early, -cursor.Fragment.Min(sample => sample.Shift));
            (cursor.Fragment, cursor.NextInFragment, cursor.End) = ([], 0, 0);
        }

        _loaded = 0;
        OnSelected();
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
            long shown = cursor.Fragment.Max(sample => sample.Shown + sample.Duration);
            TimeSpan own = Tracks[i].TimeBase.ToTimeSpan(shown + cursor.Start);
            if (end is null || own > end)
                end = own;
        }

        foreach (Cursor cursor in _cursors)
            (cursor.Fragment, cursor.NextInFragment, cursor.End) = ([], 0, 0);
        _loaded = 0;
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
        (uint Scale, long Length) movie,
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
            Duration = ToLength((long)Math.Min(table.Duration, long.MaxValue)) is > 0 and var stored ? stored : null,
        };
        IReadOnlyList<IsoBox> boxes = file.Children(trak);
        IsoBox mdia = boxes.First(box => box.TypeName == "mdia");
        track = AddHeader(source, boxes, track);
        track = track with { Language = FindLanguage(source, file.Children(mdia)), Name = FindName(source, boxes) };
        if (table.SampleEntries.Count > 0)
            track = Mp4SampleEntry.Describe(source, table.SampleEntries[0], track);
        // The box only has room for rates of 16 bits.
        if (track is { Kind: MediaKind.Audio, SampleRate: 0 })
            track = track with { SampleRate = (int)table.Timescale };
        IsoBox minf = file.Children(mdia).First(box => box.TypeName == "minf"),
            stbl = file.Children(minf).First(box => box.TypeName == "stbl");
        Mp4Edit edit = FindEdit(source, file, boxes, movie, table.Timescale);
        Mp4Samples samples = new Mp4TableSamples(table, source, file.Children(stbl), edit);
        int frame = track.Channels * track.BitsPerSample / 8;
        if (track.Codec.StartsWith("pcm", StringComparison.Ordinal) && frame > 0 && table.SampleCount > 0)
        {
            samples = new Mp4PlainSamples(source, file.Children(stbl), table.SampleCount, table.Sample(0).Duration, frame);
        }

        if (track.Duration is { } length)
            track = track with { Duration = Math.Max(length + edit.Start, 0) };
        var descriptions = new ReadOnlyMemory<byte>?[table.SampleEntries.Count];
        for (int i = 0; i < descriptions.Length; i++)
        {
            MediaTrack one = i == 0 ? track : Mp4SampleEntry.Describe(source, table.SampleEntries[i], track);
            descriptions[i] = one.Codec == track.Codec ? one.CodecData : null;
        }

        return (track, new Cursor(table.TrackId, samples, edit.Start, descriptions));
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

    private static string? FindName(MediaSource source, IReadOnlyList<IsoBox> boxes)
    {
        const int MostBytes = 1 << 12,
            Head = 8;
        Span<byte> head = stackalloc byte[Head];
        foreach (IsoBox own in boxes.Where(box => box.TypeName == "udta"))
        {
            // Files of QuickTime may end these boxes with a number that begins none.
            long end = own.PayloadOffset + own.PayloadSize;
            for (long at = own.PayloadOffset; end - at > Head; )
            {
                if (source.Bytes.ReadAt(at, head) < Head)
                    break;
                long size = BinaryPrimitives.ReadUInt32BigEndian(head);
                if (size < Head || size > end - at)
                    break;
                if (head[4..].SequenceEqual("name"u8) && size is > Head and < MostBytes)
                    return Encoding.UTF8.GetString(source.ReadKept(at + Head, size - Head, "a name")).Trim('\0');
                at += size;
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
    private static Mp4Edit FindEdit(
        MediaSource source,
        IsoBmffReader file,
        IReadOnlyList<IsoBox> boxes,
        (uint Scale, long Length) movie,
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
                long empty = 0,
                    before = 0;
                for (uint count = reader.U32(); count > 0; count--)
                {
                    long length = isLong ? reader.I64() : reader.U32(),
                        from = isLong ? reader.I64() : reader.I32();
                    reader.Skip(4);
                    if (from >= 0)
                    {
                        // Some writers take another unit, and then the track is longer than the movie.
                        bool isTold = count == 1 && length > 0 && length <= movie.Length - before + 1;
                        return new Mp4Edit(Math.Max(empty, 0) - from, isTold ? from + ToMedia(length) : null, ToMedia(1) + 1);
                    }

                    empty += ToMedia(length);
                    before += length;
                }

                return new Mp4Edit(empty, null, 0);
            }
        }

        return default;

        long ToMedia(long length) =>
            movie.Scale is > 0 and <= int.MaxValue
                ? MediaTimeBase.Scale(length, MediaTimeBase.PerSecond((int)movie.Scale), MediaTimeBase.PerSecond((int)scale))
                : 0;
    }
}
