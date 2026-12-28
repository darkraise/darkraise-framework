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
    /// <param name="IsUniform">Whether they have the channels and the sample rates they have in the first.</param>
    private sealed record Link(long Offset, long[] Starts, HashSet<int> Tracks, bool IsUniform);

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
    private long _at;
    private bool _isInHeads;
    private bool _isNextLink;

    private OggReader(MediaSource source, IReadOnlyList<MediaTrack> tracks, TimeSpan? duration, long start, List<Link>? links)
        : base(MediaFormat.Ogg, tracks, duration)
    {
        (_source, _start, _at, _links) = (source, start, start, links);
        _codecData = [.. tracks.Select(track => track.CodecData)];
        _isChanged = new bool[tracks.Count];
        _starts = new long[tracks.Count];
        _filter = new SeekFilter(tracks.Count);
    }

    /// <summary>Whether all files that stand behind each other have the same channels and sample rates.</summary>
    internal bool IsUniform => _links is null || _links.TrueForAll(link => link.IsUniform);

    internal static OggReader Open(IByteSource bytes, MediaLimits limits, CancellationToken cancellationToken)
    {
        var source = new MediaSource(bytes, limits);
        (List<OggStream> streams, long start) = ReadHeads(source, 0, cancellationToken);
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
            return new OggReader(source, tracks, null, start, null);
        int own = streams.FindIndex(stream => stream.Serial == last.Serial);
        if (own >= 0 && IsOne(source, last))
            return new OggReader(
                source,
                tracks,
                tracks[own].TimeBase.ToTimeSpan(streams[own].LengthAt(last.Granule)),
                start,
                null
            );
        (List<Link> links, TimeSpan end) = FindLinks(source, tracks, start, cancellationToken);
        return new OggReader(source, tracks, end, start, links);
    }

    private protected override bool TryReadNext(out MediaPacket packet, CancellationToken cancellationToken)
    {
        while (_waiting.Count == 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (ReadPage(_source, ref _at, cancellationToken) is not { } read)
                return _filter.TryTakeLast(out packet);
            Take(read.Page, read.Body);
        }

        packet = _waiting.Dequeue();
        return true;
    }

    private protected override void SeekTo(int lead, long time, CancellationToken cancellationToken)
    {
        _waiting.Clear();
        Link link =
            _links?.FindLast(one => one.Starts[lead] <= time && one.Tracks.Contains(lead))
            ?? new Link(_start, new long[Tracks.Count], [], true);
        (_at, _starts, _isInHeads, _isNextLink) = (link.Offset, link.Starts, false, false);
        _streams.Clear();
        _filter.Clear();
        (List<OggStream> streams, _) = ReadHeads(_source, link.Offset, cancellationToken);
        Begin(streams, true);
        if (streams.Find(stream => stream.Track == lead) is not { } own)
            return;
        MediaTimeBase unit = MediaTimeBase.PerSecond(own.SampleRate);
        long wanted = MediaTimeBase.Scale(time - link.Starts[lead], Tracks[lead].TimeBase, unit),
            at = link.Offset,
            best = at;
        bool wasBody = false;
        while (NextHead(_source, ref at, cancellationToken) is { } page)
        {
            if (page.IsFirst && wasBody)
                break;
            wasBody |= !page.IsFirst;
            if (page.Serial != own.Serial || page.Granule <= 0)
                continue;
            if (page.IsLast || own.LengthAt(page.Granule) > wanted)
                break;
            best = page.Offset;
        }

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
            if (!_isInHeads && _streams.Count > 0)
                NextLink();
            _isInHeads = true;
            if (OggStream.Begin(page, body) is { } begun)
            {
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
            };
            if (!IsSelected(stream.Track) || !_filter.Passes(packet))
                continue;
            _waiting.Enqueue(packet);
            _isChanged[stream.Track] = false;
        }
    }

    // The next of the files begins where the longest stream of this one ends.
    private void NextLink()
    {
        _starts = StartsAfter(Tracks, _starts, _streams.Values, stream => stream.End);
        _isNextLink = true;
        _streams.Clear();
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

    private static long[] StartsAfter(
        IReadOnlyList<MediaTrack> tracks,
        long[] starts,
        IEnumerable<OggStream> streams,
        Func<OggStream, long> lengthOf
    )
    {
        int longest = -1;
        long end = 0;
        foreach (OggStream stream in streams.Where(stream => stream is { Track: >= 0, SampleRate: > 0 }))
        {
            MediaTimeBase own = tracks[stream.Track].TimeBase;
            long length = MediaTimeBase.Scale(lengthOf(stream), MediaTimeBase.PerSecond(stream.SampleRate), own);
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

    // Reads the pages with which streams begin, up to the first sound.
    private static (List<OggStream> Streams, long Start) ReadHeads(
        MediaSource source,
        long at,
        CancellationToken cancellationToken
    )
    {
        const int MostPages = 4096;
        var streams = new List<OggStream>();
        var packets = new List<OggStream.Packet>();
        long start = -1;
        bool wasBody = false;
        for (int i = 0; i < MostPages && ReadPage(source, ref at, cancellationToken) is { } read; i++)
        {
            // The next file begins, and what is not ready by now never is.
            if (read.Page.IsFirst && wasBody)
                break;
            if (start < 0)
                start = read.Page.Offset;
            if (read.Page.IsFirst)
            {
                if (streams.Count == source.Limits.MaxTracks)
                    throw new ImageLimitExceededException($"The media file has more than {source.Limits.MaxTracks} tracks.");
                if (OggStream.Begin(read.Page, read.Body) is { } begun)
                    streams.Add(begun);
            }

            wasBody |= !read.Page.IsFirst;
            if (streams.Find(stream => stream.Serial == read.Page.Serial) is { IsReady: false } own)
                own.Add(read.Page, read.Body, packets, source.Limits);
            if (wasBody && streams.TrueForAll(stream => stream.IsReady))
                break;
        }

        streams.RemoveAll(stream => !stream.IsReady);
        foreach (OggStream stream in streams)
            stream.Reset();
        return (streams, Math.Max(start, 0));
    }

    private static (List<Link> Links, TimeSpan End) FindLinks(
        MediaSource source,
        MediaTrack[] tracks,
        long start,
        CancellationToken cancellationToken
    )
    {
        const int EntryBytes = 64;
        var links = new List<Link>();
        var last = new Dictionary<uint, long>();
        List<OggStream> streams = [];
        long[] starts = new long[tracks.Length];
        bool isBody = true;
        long at = start;
        while (NextHead(source, ref at, cancellationToken) is { } page)
        {
            if (page.IsFirst && isBody)
            {
                starts = End();
                source.Charge(EntryBytes + 8 * tracks.Length);
                last.Clear();
                (streams, _) = ReadHeads(source, page.Offset, cancellationToken);
                var before = new List<OggStream>();
                foreach (OggStream stream in streams)
                {
                    stream.Track = FindTrack(tracks, before, stream.Codec);
                    before.Add(stream);
                }

                links.Add(
                    new Link(
                        page.Offset,
                        starts,
                        [.. streams.Select(stream => stream.Track)],
                        streams.TrueForAll(stream =>
                            stream.Track >= 0
                            && stream.Channels == tracks[stream.Track].Channels
                            && stream.SampleRate == tracks[stream.Track].SampleRate
                        )
                    )
                );
            }

            isBody = !page.IsFirst;
            if (page.Granule >= 0)
                last[page.Serial] = page.Granule;
        }

        starts = End();
        return (links, tracks[0].TimeBase.ToTimeSpan(starts[0]));

        long[] End() => StartsAfter(tracks, starts, streams, stream => stream.LengthAt(last.GetValueOrDefault(stream.Serial)));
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
    private static bool IsOne(MediaSource source, in OggPage last)
    {
        const int Probes = 16,
            PartBytes = 1 << 16;
        long before = 0;
        byte[] part = new byte[Math.Min(PartBytes, source.Length)];
        for (int i = 1; i < Probes; i++)
        {
            long from = source.Length / Probes * i;
            int length = source.Bytes.ReadAt(from, part);
            for (int at = 0; at < length; at++)
            {
                int next = part.AsSpan(at, length - at).IndexOf("OggS"u8);
                if (next < 0)
                    break;
                at += next;
                if (OggPage.ReadHead(part.AsSpan(at, length - at), from + at) is not { Granule: >= 0 } page)
                    continue;
                if (page.Serial != last.Serial)
                    continue;
                if (page.Granule < before || page.Granule > last.Granule)
                    return false;
                before = page.Granule;
                break;
            }
        }

        return true;
    }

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
