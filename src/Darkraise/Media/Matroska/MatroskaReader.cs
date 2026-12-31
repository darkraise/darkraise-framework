using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Media.Matroska;

/// <summary>Reads Matroska and WebM files (RFC 9559).</summary>
internal sealed class MatroskaReader : MediaReader
{
    private const int DefaultScale = 1_000_000;

    /// <summary>A place where decoding can begin, by the table of the file.</summary>
    private readonly record struct Cue(long Time, long Track, long Cluster);

    /// <summary>A block, which has a frame or more.</summary>
    /// <param name="Track">The index of its track; -1 for one that the file does not tell about.</param>
    /// <param name="Offset">Where the block's element begins.</param>
    /// <param name="Data">Where its content begins.</param>
    /// <param name="Size">How many bytes that has.</param>
    /// <param name="Time">When it is shown, in the unit of the file.</param>
    /// <param name="Duration">How long; -1 when the file does not say.</param>
    /// <param name="IsKey">Whether decoding can begin with it.</param>
    /// <param name="Cut">How much of its end is not heard, in nanoseconds.</param>
    private readonly record struct Block(
        int Track,
        long Offset,
        long Data,
        long Size,
        long Time,
        long Duration,
        bool IsKey,
        long Cut
    );

    /// <summary>Goes from block to block.</summary>
    private struct Walk
    {
        internal long At;

        /// <summary>Where the cluster begins that this is in; -1 outside of clusters.</summary>
        internal long Cluster;

        internal long ClusterEnd;
        internal long ClusterTime;
    }

    private readonly MediaSource _source;
    private readonly MatroskaTrack[] _tracks;
    private readonly Dictionary<long, int> _byNumber = [];
    private readonly List<Cue> _cues;
    private readonly DecodeTimes?[] _decodeTimes;
    private readonly SeekFilter _filter;
    private readonly Queue<MediaPacket> _waiting = new();
    private readonly MediaTimeBase _unit;
    private readonly long _start;
    private readonly long _end;
    private Walk _walk;
    private long _leadStart;
    private int _lead = -1;

    private MatroskaReader(
        MediaSource source,
        MediaTimeBase unit,
        MatroskaTrack[] tracks,
        TimeSpan? duration,
        List<Cue> cues,
        long start,
        long end
    )
        : base(MediaFormat.Matroska, [.. tracks.Select(track => track.Track)], duration)
    {
        (_source, _unit, _tracks, _cues, _start, _end) = (source, unit, tracks, cues, start, end);
        for (int i = 0; i < tracks.Length; i++)
            _byNumber.TryAdd(tracks[i].Number, i);
        _decodeTimes = new DecodeTimes?[tracks.Length];
        _filter = new SeekFilter(tracks.Length);
        _walk = From(start);
    }

    internal static MatroskaReader Open(IByteSource bytes, MediaLimits limits, CancellationToken cancellationToken)
    {
        var source = new MediaSource(bytes, limits);
        long at = 0;
        Ebml.Head segment;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            segment = ReadHead(source, at) ?? throw new MalformedFileException("The Matroska file has no content.");
            if (segment.Id == MatroskaIds.Segment)
                break;
            if (segment.Size < 0)
                throw new MalformedFileException("The Matroska file has no content.");
            at = checked(at + segment.Length + segment.Size);
        }

        long content = at + segment.Length,
            end = segment.Size < 0 || segment.Size > source.Length - content ? source.Length : content + segment.Size,
            cuesAt = -1,
            tracksAt = -1,
            clusters = end;
        byte[]? info = null,
            tracks = null;
        for (at = content; at < end && ReadHead(source, at) is { } head; at += head.Length + head.Size)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (head.Id == MatroskaIds.Cluster)
            {
                clusters = at;
                break;
            }

            if (head.Size < 0 || head.Size > end - at - head.Length)
                break;
            long data = at + head.Length;
            switch (head.Id)
            {
                case MatroskaIds.SeekHead:
                    ReadSeekHead(source.ReadKept(data, head.Size, "a table"), content, ref cuesAt, ref tracksAt);
                    break;
                case MatroskaIds.Info:
                    info ??= source.ReadKept(data, head.Size, "the head of the file");
                    break;
                case MatroskaIds.Tracks:
                    tracks ??= source.ReadKept(data, head.Size, "the list of tracks");
                    break;
                case MatroskaIds.Cues:
                    cuesAt = at;
                    break;
            }
        }

        tracks ??=
            ReadAt(source, tracksAt, MatroskaIds.Tracks, end)
            ?? throw new MalformedFileException("The Matroska file does not tell which tracks it has.");
        (long scale, double length) = ReadInfo(info);
        MediaTimeBase unit = MatroskaTrack.UnitOf(scale);
        var list = new List<MatroskaTrack>();
        var elements = new Ebml(tracks);
        while (elements.TryRead(out uint id, out ReadOnlySpan<byte> entry))
        {
            if (id != MatroskaIds.TrackEntry)
                continue;
            if (list.Count == limits.MaxTracks)
                throw new ImageLimitExceededException($"The media file has more than {limits.MaxTracks} tracks.");
            list.Add(MatroskaTrack.Read(entry, list.Count, unit, limits));
        }

        return new MatroskaReader(
            source,
            unit,
            [.. list],
            length is > 0 and < long.MaxValue / 2 ? unit.ToTimeSpan((long)Math.Round(length)) : null,
            ReadCues(source, ReadAt(source, cuesAt, MatroskaIds.Cues, end), content),
            clusters,
            end
        );
    }

    private protected override bool TryReadNext(out MediaPacket packet, CancellationToken cancellationToken)
    {
        while (_waiting.Count == 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (NextBlock(ref _walk, cancellationToken) is not { } block)
                return _filter.TryTakeLast(out packet);

            if (block.Track >= 0 && IsSelected(block.Track) && !(block.Track == _lead && block.Offset < _leadStart))
                ReadFrames(block, cancellationToken);
        }

        packet = _waiting.Dequeue();
        return true;
    }

    private protected override void SeekTo(int lead, long time, CancellationToken cancellationToken)
    {
        _waiting.Clear();
        foreach (DecodeTimes? times in _decodeTimes)
            times?.Reset();
        foreach (MatroskaTrack track in _tracks)
            track.Reset();
        _filter.Clear();
        (_lead, _leadStart) = (-1, 0);
        _walk = From(_start);
        if (
            (FindByCues(lead, time, cancellationToken) ?? FindByClusters(lead, time, cancellationToken)) is not { } found
            || FindKey(_start, lead, long.MinValue, false, cancellationToken) is not { } first
            || first.Block.Offset == found.Block.Offset
        )
            return;
        _walk = From(found.From);
        for (int i = 0; i < _tracks.Length; i++)
        {
            if (i != lead)
                _filter.Begin(i, found.Block.Time, false);
        }

        if (Tracks[lead].Kind == MediaKind.Video)
            (_lead, _leadStart) = (lead, found.Block.Offset);
        else
            _filter.Begin(lead, time, true);
    }

    private (long From, Block Block)? FindByCues(int lead, long time, CancellationToken cancellationToken)
    {
        long number = _tracks[lead].Number,
            wanted = time + _tracks[lead].Delay;
        int last = _cues.FindLastIndex(cue => cue.Track == number && cue.Time <= wanted);
        if (last < 0)
            return null;
        // What belongs to the picture in the other tracks can stand a little before it.
        int before = _cues.FindLastIndex(last, cue => cue.Cluster < _cues[last].Cluster);
        return FindKey(_cues[last].Cluster, lead, time, false, cancellationToken) is { } found
            ? (before < 0 ? _start : _cues[before].Cluster, found.Block)
            : null;
    }

    private (long From, Block Block)? FindByClusters(int lead, long time, CancellationToken cancellationToken)
    {
        const int EntryBytes = 8;
        var clusters = new List<long>();
        Walk walk = From(_start);
        (long, Block)? first = null;
        while (NextCluster(ref walk, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (walk.ClusterTime - _tracks[lead].Delay > time && clusters.Count > 0)
                break;
            if ((long)clusters.Count * EntryBytes >= _source.Limits.MaxIndexBytes)
                throw new ImageLimitExceededException("The media file has more clusters than the limits allow.");
            clusters.Add(walk.Cluster);
        }

        for (int i = clusters.Count - 1; i >= 0; i--)
        {
            if (FindKey(clusters[i], lead, time, true, cancellationToken) is { } found)
            {
                first = (clusters[Math.Max(i - 1, 0)], found.Block);
                if (found.Block.Time <= time)
                    return first;
            }
        }

        return first;
    }

    // The last key frame of a track up to a time from a cluster on; the first when all are later.
    private (long Cluster, Block Block)? FindKey(
        long cluster,
        int lead,
        long time,
        bool isOneCluster,
        CancellationToken cancellationToken
    )
    {
        (long, Block)? best = null;
        Walk walk = From(cluster);
        while (NextBlock(ref walk, cancellationToken, isOneCluster ? cluster : -1) is { } block)
        {
            if (block.Track != lead || !block.IsKey)
                continue;
            if (block.Time > time)
                return best ?? (walk.Cluster, block);
            best = (walk.Cluster, block);
        }

        return best;
    }

    private static Walk From(long at) => new() { At = at, Cluster = -1 };

    // Moves to the next cluster, past what is in this one when the file tells where it ends.
    private bool NextCluster(ref Walk walk, CancellationToken cancellationToken)
    {
        long before = walk.Cluster;
        if (before >= 0 && walk.ClusterEnd < _end)
            walk = From(walk.ClusterEnd);
        else if (before >= 0)
        {
            while (NextBlock(ref walk, cancellationToken) is not null)
            {
                if (walk.Cluster != before)
                    return true;
            }

            return false;
        }

        while (walk.At < _end && ReadHead(_source, walk.At) is { } head)
        {
            if (head.Id == MatroskaIds.Cluster)
            {
                Enter(ref walk, head);
                // The time of a cluster is among its first elements.
                for (
                    long at = walk.At;
                    at < walk.ClusterEnd && ReadHead(_source, at) is { Size: >= 0 } inner;
                    at += inner.Length + inner.Size
                )
                {
                    if (inner.Id == MatroskaIds.Timestamp)
                    {
                        walk.ClusterTime = Ebml.ToNumber(_source.ReadPacketNear(at + inner.Length, Math.Min(inner.Size, 9)));
                        break;
                    }

                    if (inner.Id is MatroskaIds.SimpleBlock or MatroskaIds.BlockGroup)
                        break;
                }

                return true;
            }

            if (head.Size < 0)
                return false;
            walk.At += head.Length + head.Size;
        }

        return false;
    }

    private void Enter(ref Walk walk, Ebml.Head head)
    {
        walk.Cluster = walk.At;
        walk.At += head.Length;
        walk.ClusterEnd = head.Size < 0 || head.Size > _end - walk.At ? _end : walk.At + head.Size;
        walk.ClusterTime = 0;
    }

    private Block? NextBlock(ref Walk walk, CancellationToken cancellationToken, long only = -1)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (walk.Cluster >= 0 && walk.At >= walk.ClusterEnd)
                (walk.At, walk.Cluster) = (walk.ClusterEnd, -1);
            if (only >= 0 && walk.Cluster < 0 && walk.At != only)
                return null;
            if (walk.At >= _end || ReadHead(_source, walk.At) is not { } head)
                return null;
            long at = walk.At,
                data = at + head.Length;
            if (head.Id == MatroskaIds.Cluster)
            {
                // One whose length is not told ends where the next begins.
                if (only >= 0 && at != only)
                    return null;
                Enter(ref walk, head);
                continue;
            }

            // What is cut off at the end of the file is left out.
            if (head.Size < 0 || head.Size > _end - data)
                return null;
            walk.At = data + head.Size;
            if (walk.Cluster < 0)
                continue;
            if (MatroskaIds.IsAtTop(head.Id))
            {
                walk.Cluster = -1;
                continue;
            }

            if (head.Id == MatroskaIds.Timestamp)
                walk.ClusterTime = Ebml.ToNumber(_source.ReadPacketNear(data, head.Size));
            else if (head.Id == MatroskaIds.SimpleBlock)
                return ReadBlock(at, data, head.Size, walk.ClusterTime, -1, null, 0);
            else if (head.Id == MatroskaIds.BlockGroup && ReadGroup(at, data, head.Size, walk.ClusterTime) is { } block)
                return block;
        }
    }

    private Block? ReadGroup(long offset, long at, long size, long clusterTime)
    {
        long end = at + size,
            data = -1,
            length = 0,
            duration = -1,
            cut = 0;
        bool isKey = true;
        while (at < end && ReadHead(_source, at) is { } head)
        {
            long inner = at + head.Length;
            if (head.Size < 0 || head.Size > end - inner)
                throw new MalformedFileException("The media file is damaged: a block of the Matroska file is not whole.");
            if (head.Id == MatroskaIds.Block)
                (data, length) = (inner, head.Size);
            else if (head.Id == MatroskaIds.BlockDuration)
                duration = Ebml.ToNumber(_source.ReadPacketNear(inner, head.Size));
            else if (head.Id == MatroskaIds.ReferenceBlock)
                isKey = false;
            else if (head.Id == MatroskaIds.DiscardPadding && head.Size is > 0 and <= 8)
                cut = ReadCut(inner, (int)head.Size);
            at = inner + head.Size;
        }

        return data < 0 ? null : ReadBlock(offset, data, length, clusterTime, duration, isKey, cut);
    }

    private long ReadCut(long at, int length)
    {
        const long MostNanoseconds = 1L << 40;
        // It has a sign: what is negative stands for silence that is added.
        long value = 0;
        foreach (byte part in _source.ReadPacketNear(at, length))
            value = value << 8 | part;
        value = value << (64 - 8 * length) >> (64 - 8 * length);
        return Math.Clamp(value, 0, MostNanoseconds);
    }

    private Block ReadBlock(long offset, long data, long size, long clusterTime, long duration, bool? isKey, long cut)
    {
        Span<byte> start = stackalloc byte[Ebml.MostHead];
        start = start[..(int)Math.Min(size, start.Length)];
        start = start[.._source.ReadNear(data, start)];
        if (Ebml.ReadNumber(start, out int length) is not { } number || start.Length < length + 3)
            throw new MalformedFileException("The media file is damaged: a block of the Matroska file is not whole.");
        int track = _byNumber.GetValueOrDefault(number, -1);
        long time = clusterTime + BinaryPrimitives.ReadInt16BigEndian(start[length..]) - (track < 0 ? 0 : _tracks[track].Delay);
        bool isKeyFrame = (isKey ?? (start[length + 2] & 0x80) != 0) || (track >= 0 && Tracks[track].Kind != MediaKind.Video);
        return new Block(track, offset, data, size, time, duration, isKeyFrame, cut);
    }

    private void ReadFrames(in Block block, CancellationToken cancellationToken)
    {
        MatroskaTrack track = _tracks[block.Track];
        ReadOnlyMemory<byte> all = _source.ReadPacketNear(block.Data, block.Size);
        Ebml.ReadNumber(all.Span, out int length);
        int flags = all.Span[length + 2];
        ReadOnlyMemory<byte> data = all[(length + 3)..];
        List<int>? sizes = ReadLacing(ref data, flags >> 1 & 3);
        long time = block.Time;
        // Rounded one by one, the times of many frames would drift.
        double exact = time;
        int count = sizes?.Count ?? 1;
        long left = _source.Limits.MaxPacketBytes;
        for (int i = 0; i < count; i++)
        {
            ReadOnlyMemory<byte> frame = sizes is null ? data : data[..sizes[i]];
            data = data[frame.Length..];
            if (!track.Track.IsEncrypted)
            {
                frame = track.Decode(frame, false, _source.Limits, ref left);
            }
            exact += block.Duration >= 0 ? (double)block.Duration / count : track.DurationOf(frame.Span);
            long duration = (long)Math.Round(exact) - time;
            // Some writers tell the time of the whole packet, and others only that of what is heard.
            long cut = i == count - 1 ? block.Cut : 0;
            if (cut > 0)
            {
                long whole = (long)Math.Round(track.DurationOf(frame.Span)),
                    lost = MediaTimeBase.Scale(cut, MediaTimeBase.PerSecond(1_000_000_000), _unit);
                duration = Math.Max(whole > 0 ? Math.Min(duration, whole - lost) : duration - lost, 0);
            }

            long decoded = track.IsReordered ? DecodeTimeOf(block.Track, time, cancellationToken) : time;
            var packet = new MediaPacket(block.Track, time, decoded, duration, block.IsKey, frame) { Cut = cut };
            if (_filter.Passes(packet))
                _waiting.Enqueue(packet);

            time = (long)Math.Round(exact);
        }
    }

    private static List<int>? ReadLacing(ref ReadOnlyMemory<byte> data, int kind)
    {
        const int Xiph = 1,
            Fixed = 2;
        if (kind == 0)
            return null;
        var reader = new MediaBytes(data.Span, "a block of the Matroska file");
        int count = reader.U8() + 1;
        var sizes = new List<int>(count);
        long sum = 0;
        if (kind == Fixed)
        {
            if (reader.Remaining % count != 0)
                throw new MalformedFileException("The media file is damaged: the frames of a block do not fit.");
            data = data[reader.Position..];
            return [.. Enumerable.Repeat(data.Length / count, count)];
        }

        for (int i = 0; i < count - 1; i++)
        {
            long size = 0;
            if (kind == Xiph)
            {
                byte part;
                do size += part = reader.U8();
                while (part == 255);
            }
            else
            {
                long number =
                    Ebml.ReadNumber(reader.Rest, out int length)
                    ?? throw new MalformedFileException("The media file is damaged: the frames of a block do not fit.");
                reader.Skip(length);
                // All but the first tell how much larger they are than the one before.
                size = i == 0 ? number : sizes[^1] + number - ((1L << 7 * length - 1) - 1);
            }

            sum += size;
            if (size < 0 || sum > reader.Remaining)
                throw new MalformedFileException("The media file is damaged: the frames of a block do not fit.");
            sizes.Add((int)size);
        }

        if (sum > reader.Remaining)
            throw new MalformedFileException("The media file is damaged: the frames of a block do not fit.");
        sizes.Add((int)(reader.Remaining - sum));
        data = data[reader.Position..];
        return sizes;
    }

    // The file does not tell when pictures are decoded, so their order is looked at when the first is read.
    private long DecodeTimeOf(int track, long time, CancellationToken cancellationToken)
    {
        const int MostPictures = 128,
            MostBlocks = 4096;
        if (_decodeTimes[track] is not { } times)
        {
            var shown = new List<long>();
            Walk walk = From(_start);
            for (
                int i = 0;
                i < MostBlocks && shown.Count < MostPictures && NextBlock(ref walk, cancellationToken) is { } block;
                i++
            )
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (block.Track == track)
                    shown.Add(block.Time);
            }

            _decodeTimes[track] = times = DecodeTimes.Measure(shown, DecodeTimes.DepthOf(Tracks[track]));
        }

        if (times.IsAtStart)
        {
            long earliest = time;
            Walk walk = _walk;
            for (
                int i = 0, left = DecodeTimes.MostDepth;
                i < MostBlocks && left > 0 && NextBlock(ref walk, cancellationToken) is { } block;
                i++
            )
            {
                if (block.Track != track)
                    continue;
                // The next key picture begins another group.
                if (block.IsKey)
                    break;
                earliest = Math.Min(earliest, block.Time);
                left--;
            }

            times.Begin(earliest);
        }

        return times.Next(time);
    }

    private static Ebml.Head? ReadHead(MediaSource source, long at)
    {
        Span<byte> bytes = stackalloc byte[Ebml.MostHead];
        return Ebml.ReadHead(bytes[..source.ReadNear(at, bytes)]);
    }

    private static byte[]? ReadAt(MediaSource source, long at, uint id, long end) =>
        at < 0
        || at >= end
        || ReadHead(source, at) is not { Size: >= 0 } head
        || head.Id != id
        || head.Size > end - at - head.Length
            ? null
            : source.ReadKept(at + head.Length, head.Size, "a table");

    private static void ReadSeekHead(ReadOnlySpan<byte> table, long content, ref long cuesAt, ref long tracksAt)
    {
        var entries = new Ebml(table);
        while (entries.TryRead(out uint id, out ReadOnlySpan<byte> entry))
        {
            if (id != MatroskaIds.Seek)
                continue;
            long wanted = 0,
                position = -1;
            var parts = new Ebml(entry);
            while (parts.TryRead(out uint part, out ReadOnlySpan<byte> value))
            {
                if (part == MatroskaIds.SeekId)
                    wanted = Ebml.ToNumber(value);
                else if (part == MatroskaIds.SeekPosition)
                    position = Ebml.ToNumber(value);
            }

            if (position < 0 || position > long.MaxValue - content)
                continue;
            if (wanted == MatroskaIds.Cues)
                cuesAt = content + position;
            else if (wanted == MatroskaIds.Tracks)
                tracksAt = content + position;
        }
    }

    private static (long Scale, double Length) ReadInfo(byte[]? info)
    {
        long scale = DefaultScale;
        double length = 0;
        var elements = new Ebml(info);
        while (elements.TryRead(out uint id, out ReadOnlySpan<byte> value))
        {
            if (id == MatroskaIds.TimestampScale)
                scale = Ebml.ToNumber(value);
            else if (id == MatroskaIds.Duration)
                length = Ebml.ToDouble(value);
        }

        return scale is > 0 and <= int.MaxValue
            ? (scale, length)
            : throw new MalformedFileException("The media file is damaged: the Matroska file has no unit of time.");
    }

    private static List<Cue> ReadCues(MediaSource source, byte[]? table, long content)
    {
        const int EntryBytes = 24;
        var cues = new List<Cue>();
        var points = new Ebml(table);
        while (points.TryRead(out uint id, out ReadOnlySpan<byte> point))
        {
            if (id != MatroskaIds.CuePoint)
                continue;
            long time = 0;
            var parts = new Ebml(point);
            while (parts.TryRead(out uint part, out ReadOnlySpan<byte> value))
            {
                if (part == MatroskaIds.CueTime)
                    time = Ebml.ToNumber(value);
                if (part != MatroskaIds.CueTrackPositions)
                    continue;
                long track = 0,
                    cluster = -1;
                var place = new Ebml(value);
                while (place.TryRead(out uint inner, out ReadOnlySpan<byte> number))
                {
                    if (inner == MatroskaIds.CueTrack)
                        track = Ebml.ToNumber(number);
                    else if (inner == MatroskaIds.CueClusterPosition)
                        cluster = Ebml.ToNumber(number);
                }

                if (cluster < 0 || cluster > long.MaxValue - content)
                    continue;
                source.Charge(EntryBytes);
                cues.Add(new Cue(time, track, content + cluster));
            }
        }

        cues.Sort((one, other) => one.Time.CompareTo(other.Time));
        return cues;
    }
}
