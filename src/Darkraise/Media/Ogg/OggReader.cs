using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Media.Ogg;

/// <summary>
/// Reads Ogg files with Opus, Vorbis or FLAC, also several one after the other, which are then one file whose times go on.
/// </summary>
internal sealed class OggReader : MediaReader
{
    /// <summary>One of the files that stand behind each other in a chained file.</summary>
    /// <param name="Offset">Where it begins.</param>
    /// <param name="Starts">When it begins, in the unit of each track.</param>
    /// <param name="Tracks">The tracks that go on in it.</param>
    private sealed record Link(long Offset, long[] Starts, HashSet<int> Tracks);

    /// <summary>What the pages of one of these files call its time 0.</summary>
    /// <param name="Offset">Where the file begins.</param>
    /// <param name="Time">The time.</param>
    /// <param name="Unit">Its unit.</param>
    private readonly record struct Origin(long Offset, long Time, MediaTimeBase Unit);

    private readonly MediaSource _source;
    private readonly long _start;
    private readonly List<Link>? _links;
    private readonly Queue<MediaPacket> _waiting = new();
    private readonly List<OggStream.Packet> _packets = [];
    private readonly ReadOnlyMemory<byte>[] _codecData;
    private readonly bool[] _isChanged;
    private readonly SeekFilter _filter;
    private Dictionary<uint, OggStream> _streams = [];
    private long[] _starts;
    private Origin _origin;
    private long _at;
    private int _link = -1;
    private long _stop = long.MaxValue;
    private bool _isInHeads;
    private bool _isNextLink;

    private OggReader(MediaSource source, IReadOnlyList<MediaTrack> tracks, TimeSpan? duration, Origin origin, List<Link>? links)
        : base(MediaFormat.Ogg, tracks, duration, origin.Unit.ToTimeSpan(origin.Time))
    {
        (_source, _start, _at, _origin, _links) = (source, origin.Offset, origin.Offset, origin, links);
        _codecData = [.. tracks.Select(track => track.CodecData)];
        _isChanged = new bool[tracks.Count];
        _starts = new long[tracks.Count];
        _filter = new SeekFilter(tracks.Count);
    }

    /// <summary>Opens a file.</summary>
    /// <param name="bytes">Its bytes.</param>
    /// <param name="limits">What it may cost.</param>
    /// <param name="cancellationToken">Ends the work.</param>
    /// <param name="isUniform">
    /// Whether of several files behind each other those are left out that come from the first one on that is damaged at its
    /// start or has other channels or another sample rate.
    /// </param>
    /// <param name="mostWalked">How long a file may be of which all pages have to be read.</param>
    internal static OggReader Open(
        IByteSource bytes,
        MediaLimits limits,
        CancellationToken cancellationToken,
        bool isUniform = false,
        long mostWalked = long.MaxValue
    )
    {
        var source = new MediaSource(bytes, limits);
        (List<OggStream> streams, Origin origin) = ReadHeads(source, 0, cancellationToken);
        if (streams.Count == 0)
            throw new UnsupportedFormatException("The Ogg file has no Opus, Vorbis or FLAC sound.");
        MediaTrack[] tracks =
        [
            .. streams.Select(
                (stream, index) =>
                    new MediaTrack
                    {
                        Index = index,
                        Id = stream.Serial,
                        Kind = MediaKind.Audio,
                        Codec = stream.Codec,
                        CodecData = stream.CodecData,
                        TimeBase = MediaTimeBase.PerSecond(stream.SampleRate),
                        SampleRate = stream.SampleRate,
                        Channels = stream.Channels,
                    }
            ),
        ];
        if (FindLastPage(source) is not { } last)
            return new OggReader(source, tracks, null, origin, null);
        int own = streams.FindIndex(stream => stream.Serial == last.Serial);
        if (own >= 0 && IsOne(source, last.Serial, last.Granule))
            return new OggReader(
                source,
                tracks,
                tracks[own].TimeBase.ToTimeSpan(streams[own].LengthAt(last.Granule)),
                origin,
                null
            );
        if (source.Length - origin.Offset > mostWalked)
            throw new ImageLimitExceededException(
                $"The length of the Ogg file is not looked for in more than {mostWalked} bytes."
            );
        (List<Link> links, TimeSpan end, long stop) = FindLinks(source, tracks, origin, isUniform, cancellationToken);
        return new OggReader(source, tracks, end, origin, links) { _stop = stop };
    }

    /// <summary>
    /// Finds how long a file plays, with all that stand behind each other in it; null where that is not known, or could only be found
    /// by reading more than allowed.
    /// </summary>
    /// <param name="bytes">Its bytes.</param>
    /// <param name="serial">The number of a stream in the first of them.</param>
    /// <param name="last">What the last page with that number tells; null where none is near the end.</param>
    /// <param name="mostBytes">How much may be read of a file whose end does not tell it.</param>
    internal static TimeSpan? FindDuration(IByteSource bytes, uint serial, long? last, long mostBytes)
    {
        // The start and the end of a file, and the places in it that IsOne looks at, all of them twice.
        const int FixedBytes = 1 << 22;
        MediaLimits limits = MediaLimits.Default;
        limits = limits with { MaxIndexBytes = Math.Min(limits.MaxIndexBytes, mostBytes) };
        bytes = new BoundedSource(bytes, mostBytes + FixedBytes);
        try
        {
            var source = new MediaSource(bytes, limits);
            // Next to sound of a codec that is not known, the last page of the file does not tell enough.
            if (
                last is { } granule
                && ReadHeads(source, 0, CancellationToken.None).Streams.Find(stream => stream.Serial == serial) is { } own
                && IsOne(source, serial, granule)
            )
                return MediaTimeBase.PerSecond(own.SampleRate).ToTimeSpan(own.LengthAt(granule));
            return Open(bytes, limits, CancellationToken.None, mostWalked: mostBytes).Duration;
        }
        catch (FileFormatException)
        {
            return null;
        }
    }

    /// <summary>A file of which only so much is read: noise can make a walk read the same bytes again and again.</summary>
    private sealed class BoundedSource(IByteSource source, long most) : IByteSource
    {
        private long _read;

        public long Length => source.Length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            int read = source.ReadAt(offset, destination);
            _read += read;
            return _read <= most
                ? read
                : throw new ImageLimitExceededException(
                    $"The length of the Ogg file is not looked for in more than {most} bytes."
                );
        }

        // The file belongs to whoever opened it.
        public void Dispose() { }
    }

    private protected override bool TryReadNext(out MediaPacket packet, CancellationToken cancellationToken)
    {
        while (_waiting.Count == 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (ReadPage(_source, ref _at, cancellationToken) is not { } read || read.Page.Offset >= _stop)
                return _filter.TryTakeLast(out packet);
            Take(read.Page, read.Body);
        }

        packet = _waiting.Dequeue();
        return true;
    }

    private protected override void SeekTo(int lead, long time, CancellationToken cancellationToken)
    {
        _waiting.Clear();
        _link = _links?.FindLastIndex(one => one.Starts[lead] <= time && one.Tracks.Contains(lead)) ?? -1;
        Link link = _link >= 0 ? _links![_link] : new Link(_start, new long[Tracks.Count], []);
        (_at, _starts, _isInHeads, _isNextLink) = (link.Offset, link.Starts, false, false);
        _streams.Clear();
        _filter.Clear();
        (List<OggStream> streams, _origin) = ReadHeads(_source, link.Offset, cancellationToken);
        Begin(streams, true);
        if (streams.Find(stream => stream.Track == lead) is not { } own)
            return;
        MediaTimeBase unit = MediaTimeBase.PerSecond(own.SampleRate);
        long wanted = MediaTimeBase.Scale(time - link.Starts[lead], Tracks[lead].TimeBase, unit),
            at = link.Offset;
        // The last pages before the place, of which the nearest that is whole is taken.
        const int MostPlaces = 64;
        var places = new Queue<OggPage>();
        bool wasBody = false,
            isInOrder = true;
        OggPage? before = null;
        long latest = 0;
        while (NextHead(_source, ref at, cancellationToken) is { } page)
        {
            if (page.IsFirst && wasBody || page.Offset >= _stop)
                break;
            wasBody |= !page.IsFirst;
            if (page.Serial != own.Serial)
                continue;
            // When the packets of such a page begin is told by the pages before it.
            bool isUntimed = page.Granule < 0 && page.Lacing.Any(length => length < 255);
            isInOrder &= !isUntimed && (before is null || page.Sequence > before.Sequence);
            before = page;
            if (page.IsFirst || page.Granule <= 0 || page.Offset <= own.HeadsAt)
                continue;
            isInOrder &= page.Granule >= latest;
            latest = page.Granule;
            if (page.IsLast || own.LengthAt(page.Granule) > wanted)
                break;
            if (places.Count == MostPlaces)
                places.Dequeue();
            places.Enqueue(page);
        }

        // In a damaged file only what is read from the start tells for sure what is heard.
        long best = isInOrder
            ? places.Reverse().Where(place => IsWhole(_source, place)).Select(place => place.Offset).FirstOrDefault(link.Offset)
            : link.Offset;

        // Pages before the sound have to be read again for nothing but their number.
        if (best != link.Offset)
        {
            _at = best;
            foreach (OggStream stream in streams)
                stream.Reset();
        }
        else
        {
            _streams.Clear();
        }

        if (time <= 0)
            return;
        for (int i = 0; i < Tracks.Count; i++)
            _filter.Begin(i, MediaTimeBase.Scale(time, Tracks[lead].TimeBase, Tracks[i].TimeBase), i == lead);
    }

    private void Take(OggPage page, byte[] body)
    {
        if (page.IsFirst)
        {
            if (!_isInHeads)
                NextLink(page.Offset);
            _isInHeads = true;
            if (OggStream.Begin(page, body) is { } begun)
            {
                if (!_streams.ContainsKey(page.Serial))
                    CheckCount(_streams.Count, _source.Limits);
                begun.BeginAt(_origin.Time, _origin.Unit);
                begun.Track = FindTrack(Tracks, _streams.Values, begun.Codec);
                _streams[page.Serial] = begun;
            }
        }
        else
        {
            _isInHeads = false;
        }

        if (!_streams.TryGetValue(page.Serial, out OggStream? stream))
            return;
        bool wasReady = stream.IsReady;
        _packets.Clear();
        stream.Add(page, body, _packets, _source.Limits);
        if (stream.Track < 0)
            return;
        if (stream.IsReady && !wasReady)
            Compare(stream);
        MediaTimeBase unit = MediaTimeBase.PerSecond(stream.SampleRate),
            own = Tracks[stream.Track].TimeBase;
        foreach (OggStream.Packet one in _packets)
        {
            long time = MediaTimeBase.Scale(one.Start, unit, own),
                duration = MediaTimeBase.Scale(one.Start + one.Samples, unit, own) - time;
            time += _starts[stream.Track];
            var packet = new MediaPacket(stream.Track, time, time, duration, true, one.Data)
            {
                CodecData = _isChanged[stream.Track] ? _codecData[stream.Track] : default,
                Cut = MediaTimeBase.Scale(one.Cut, unit, MediaTimeBase.PerSecond(1_000_000_000)),
            };
            if (!IsSelected(stream.Track) || !_filter.Passes(packet))
                continue;
            _waiting.Enqueue(packet);
            _isChanged[stream.Track] = false;
        }
    }

    // The next of the files begins where the longest stream of this one ends, which is not known for sure behind a seek.
    private void NextLink(long offset)
    {
        if (_streams.Count > 0)
        {
            _starts = StartsAfter(Tracks, _starts, _streams.Values);
            _isNextLink = true;
            _streams.Clear();
        }

        if (_origin.Offset != offset)
            _origin = FindOrigin(offset);
        while (_links is not null && _link + 1 < _links.Count && _links[_link + 1].Offset <= offset)
            _link++;
        if (_link >= 0 && _links![_link].Offset == offset)
            _starts = _links[_link].Starts;
    }

    private Origin FindOrigin(long offset)
    {
        try
        {
            return ReadHeads(_source, offset, CancellationToken.None).Origin;
        }
        catch (FileFormatException)
        {
            // It fails again when these pages are read.
            return new Origin(offset, 0, MediaTimeBase.PerSecond(1));
        }
    }

    private void Begin(List<OggStream> streams, bool isSought)
    {
        _streams = streams.ToDictionary(stream => stream.Serial);
        var before = new List<OggStream>();
        foreach (OggStream stream in streams)
        {
            stream.Track = FindTrack(Tracks, before, stream.Codec);
            before.Add(stream);
            if (isSought && stream.Track >= 0)
                Compare(stream);
        }
    }

    private void Compare(OggStream stream)
    {
        if (!_isNextLink && stream.CodecData.Span.SequenceEqual(_codecData[stream.Track].Span))
            return;
        _codecData[stream.Track] = stream.CodecData;
        _isChanged[stream.Track] = true;
    }

    private static long[] StartsAfter(IReadOnlyList<MediaTrack> tracks, long[] starts, IEnumerable<OggStream> streams)
    {
        int longest = -1;
        long end = 0;
        foreach (OggStream stream in streams.Where(stream => stream is { Track: >= 0, SampleRate: > 0 }))
        {
            MediaTimeBase own = tracks[stream.Track].TimeBase;
            long length = MediaTimeBase.Scale(stream.End, MediaTimeBase.PerSecond(stream.SampleRate), own);
            if (longest < 0 || MediaTimeBase.Compare(length, own, end, tracks[longest].TimeBase) > 0)
                (longest, end) = (stream.Track, length);
        }

        return longest < 0
            ? starts
            : [.. starts.Select((start, i) => start + MediaTimeBase.Scale(end, tracks[longest].TimeBase, tracks[i].TimeBase))];
    }

    // The first track of a codec that no other stream has taken.
    private static int FindTrack(IReadOnlyList<MediaTrack> tracks, IReadOnlyCollection<OggStream> streams, string codec)
    {
        for (int i = 0; i < tracks.Count; i++)
        {
            if (tracks[i].Codec == codec && !streams.Any(stream => stream.Track == i))
                return i;
        }

        return -1;
    }

    // Reads the pages with which streams begin, up to the first sound of each that tells its time.
    private static (List<OggStream> Streams, Origin Origin) ReadHeads(
        MediaSource source,
        long at,
        CancellationToken cancellationToken
    )
    {
        const int MostPages = 4096,
            MostPagesOfSound = 256;
        var streams = new List<OggStream>();
        var packets = new List<OggStream.Packet>();
        long start = -1,
            end = 0;
        bool wasBody = false,
            isDamaged = false;
        int sound = 0;
        for (int i = 0; i < MostPages && sound < MostPagesOfSound && ReadPage(source, ref at, cancellationToken) is { } read; i++)
        {
            // The next file begins, and what is not ready by now never is.
            if (read.Page.IsFirst && wasBody)
                break;
            if (start < 0)
                start = read.Page.Offset;
            else
                isDamaged |= read.Page.Offset != end;
            end = read.Page.End;
            if (read.Page.IsFirst)
            {
                CheckCount(streams.Count, source.Limits);
                if (OggStream.Begin(read.Page, read.Body) is { } begun)
                    streams.Add(begun);
            }

            wasBody |= !read.Page.IsFirst;
            if (streams.Find(stream => stream.Serial == read.Page.Serial) is { First: null } own)
            {
                bool wasReady = own.IsReady;
                own.IsBehindDamage = isDamaged;
                packets.Clear();
                try
                {
                    own.Add(read.Page, read.Body, packets, source.Limits);
                }
                catch (FileFormatException) when (wasReady)
                {
                    // Damaged sound fails when it is read.
                }
            }

            if (!wasBody || !streams.TrueForAll(stream => stream.IsReady))
                continue;
            sound++;
            if (streams.TrueForAll(stream => stream.First is not null))
                break;
        }

        streams.RemoveAll(stream => !stream.IsReady);
        Origin origin = FirstOf(streams, Math.Max(start, 0));
        foreach (OggStream stream in streams)
        {
            stream.Reset();
            stream.BeginAt(origin.Time, origin.Unit);
        }

        return (streams, origin);
    }

    // The time 0 is where the first of the streams begins.
    private static Origin FirstOf(List<OggStream> streams, long offset)
    {
        Origin? first = null;
        foreach (OggStream stream in streams)
        {
            if (stream.First is not { } time)
                continue;
            MediaTimeBase unit = MediaTimeBase.PerSecond(stream.SampleRate);
            if (first is not { } before || MediaTimeBase.Compare(time, unit, before.Time, before.Unit) < 0)
                first = new Origin(offset, time, unit);
        }

        return first ?? new Origin(offset, 0, MediaTimeBase.PerSecond(1));
    }

    // Reads the whole file as it is read when it is played, so that a damaged page counts here if it counts there.
    private static (List<Link> Links, TimeSpan End, long Stop) FindLinks(
        MediaSource source,
        MediaTrack[] tracks,
        Origin origin,
        bool isUniform,
        CancellationToken cancellationToken
    )
    {
        const int EntryBytes = 64;
        var links = new List<Link>();
        var reader = new OggReader(source, tracks, null, origin, null);
        long offset = origin.Offset;
        while (ReadPage(source, ref reader._at, cancellationToken) is { } read)
        {
            if (read.Page.IsFirst && !reader._isInHeads)
            {
                if (!TryAddLink())
                    return (links, tracks[0].TimeBase.ToTimeSpan(reader._starts[0]), offset);
                offset = read.Page.Offset;
            }

            try
            {
                reader.Take(read.Page, read.Body);
            }
            catch (MalformedFileException) when (isUniform && links.Count > 0)
            {
                return (links, tracks[0].TimeBase.ToTimeSpan(reader._starts[0]), offset);
            }

            reader._waiting.Clear();
        }

        return TryAddLink()
            ? (
                links,
                tracks[0].TimeBase.ToTimeSpan(StartsAfter(tracks, reader._starts, reader._streams.Values)[0]),
                long.MaxValue
            )
            : (links, tracks[0].TimeBase.ToTimeSpan(reader._starts[0]), offset);

        bool TryAddLink()
        {
            OggStream[] streams = [.. reader._streams.Values.Where(stream => stream.IsReady)];
            if (streams.Length == 0)
                return true;
            if (isUniform && links.Count > 0 && !Array.TrueForAll(streams, IsLikeTrack))
                return false;
            source.Charge(EntryBytes + 8 * tracks.Length);
            links.Add(new Link(offset, reader._starts, [.. streams.Select(stream => stream.Track)]));
            return true;
        }

        bool IsLikeTrack(OggStream stream) =>
            stream.Track >= 0
            && stream.Channels == tracks[stream.Track].Channels
            && stream.SampleRate == tracks[stream.Track].SampleRate;
    }

    private static OggPage? FindLastPage(MediaSource source)
    {
        const int MostBytes = 1 << 17;
        long from = Math.Max(source.Length - MostBytes, 0);
        byte[] end = source.ReadPacket(from, source.Length - from);
        for (int at = end.Length; (at = end.AsSpan(0, at).LastIndexOf("OggS"u8)) >= 0; )
        {
            if (OggPage.ReadHead(end.AsSpan(at), from + at) is { Granule: >= 0 } page && page.End <= source.Length)
                return page;
        }

        return null;
    }

    // Files behind each other may have the same number, and then the pages tell by their times.
    private static bool IsOne(MediaSource source, uint serial, long last)
    {
        const int Probes = 16,
            PartBytes = 1 << 16;
        long before = 0,
            done = 0;
        bool wasBody = false;
        byte[] part = new byte[Math.Min(PartBytes, source.Length)];
        for (int i = 0; i < Probes; i++)
        {
            long from = Math.Max(source.Length / Probes * i, done);
            int length = source.Bytes.ReadAt(from, part);
            for (int at = 0; at < length; at++)
            {
                int next = part.AsSpan(at, length - at).IndexOf("OggS"u8);
                if (next < 0)
                    break;
                at += next;
                if (OggPage.ReadHead(part.AsSpan(at, length - at), from + at) is not { } page)
                    continue;
                if (page.IsFirst && wasBody)
                    return false;
                wasBody |= !page.IsFirst;
                done = from + at + 1;
                if (page.Granule < 0 || page.Serial != serial)
                    continue;
                if (page.Granule < before || page.Granule > last)
                    return false;
                before = page.Granule;
            }
        }

        return true;
    }

    private static void CheckCount(int streams, MediaLimits limits)
    {
        if (streams >= limits.MaxTracks)
            throw new ImageLimitExceededException($"The media file has more than {limits.MaxTracks} tracks.");
    }

    private static bool IsWhole(MediaSource source, OggPage page) =>
        OggPage.IsWhole(source.ReadPacketNear(page.Offset, page.End - page.Offset));

    // The next page whose checksum is right.
    private static (OggPage Page, byte[] Body)? ReadPage(MediaSource source, ref long at, CancellationToken cancellationToken)
    {
        while (NextHead(source, ref at, cancellationToken) is { } page)
        {
            byte[] all = source.ReadPacketNear(page.Offset, page.End - page.Offset);
            if (OggPage.IsWhole(all))
                return (page, all[(int)(page.BodyOffset - page.Offset)..]);
        }

        return null;
    }

    // The next start of a page, past what is none; null at the end of the file.
    private static OggPage? NextHead(MediaSource source, ref long at, CancellationToken cancellationToken)
    {
        const int PartBytes = 1 << 12;
        Span<byte> bytes = stackalloc byte[PartBytes];
        while (at < source.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReadOnlySpan<byte> part = bytes[..source.Bytes.ReadAt(at, bytes[..OggPage.MostHead])];
            if (OggPage.ReadHead(part, at) is { } page)
            {
                if (page.End > source.Length)
                    return null;
                at = page.End;
                return page;
            }

            part = bytes[..source.Bytes.ReadAt(at, bytes)];
            int next = part.Length < 4 ? -1 : part[1..].IndexOf("OggS"u8);
            at += next >= 0 ? next + 1 : Math.Max(part.Length - 3, 1);
        }

        return null;
    }
}
