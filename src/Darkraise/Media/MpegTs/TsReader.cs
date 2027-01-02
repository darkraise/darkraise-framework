using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Media.MpegTs;

/// <summary>Reads MPEG transport streams, also those of Blu-ray discs (ISO/IEC 13818-1).</summary>
internal sealed class TsReader : MediaReader
{
    /// <summary>How many bytes tell whether a file is one.</summary>
    internal const int ProbeBytes = 2048;

    private const long Wrap = 1L << 33;
    private const int BackBytes = 1 << 18;

    private static readonly MediaTimeBase s_unit = MediaTimeBase.PerSecond(TsStream.UnitsPerSecond);

    private readonly MediaSource _source;
    private readonly TsDemuxer _demuxer;
    private readonly TsStream[] _streams;
    private readonly Queue<MediaPacket> _waiting = new();
    private readonly List<TsStream.Packet> _packets = [];
    private readonly SeekFilter _filter;
    private readonly long _start;
    private readonly long _firstPacket;
    private readonly int _packetSize;
    private long _reference;

    // Files can stand one behind the other in one, each with times of its own. What is added to those of each, in which of them a
    // track is, when its last piece was, and when its last packet was decoded.
    private readonly List<long> _shifts = [0];
    private readonly int[] _parts;
    private readonly long?[] _lastTimes;
    private readonly long[] _lastDecoded;
    private long _latest = long.MinValue;
    private long _step;
    private long _leadStart;
    private int _lead = -1;
    private bool _isAtEnd;

    private TsReader(
        MediaSource source,
        TsDemuxer demuxer,
        TsStream[] streams,
        IReadOnlyList<MediaTrack> tracks,
        long start,
        TimeSpan? duration,
        (long Offset, int Size) packets
    )
        : base(MediaFormat.MpegTs, tracks, duration, s_unit.ToTimeSpan(start))
    {
        (_source, _demuxer, _streams, _start, _reference) = (source, demuxer, streams, start, start);
        (_firstPacket, _packetSize) = packets;
        _filter = new SeekFilter(streams.Length);
        (_parts, _lastTimes, _lastDecoded) = (new int[streams.Length], new long?[streams.Length], new long[streams.Length]);
        _lastDecoded.AsSpan().Fill(long.MinValue);
    }

    /// <summary>Finds how far packets are apart, and where the first is; 0 when the file is no transport stream.</summary>
    internal static int FindPacketSize(ReadOnlySpan<byte> start, out int offset)
    {
        const int Fewest = 3;
        foreach (int size in (ReadOnlySpan<int>)[188, 192, 204])
        {
            for (offset = 0; offset < size; offset++)
            {
                int count = 0;
                for (int at = offset; at < start.Length; at += size)
                {
                    count = start[at] == TsDemuxer.Sync ? count + 1 : -1;
                    if (count < 0)
                        break;
                }

                if (count >= Fewest)
                    return size;
            }
        }

        offset = 0;
        return 0;
    }

    internal static TsReader Open(IByteSource bytes, MediaLimits limits, CancellationToken cancellationToken)
    {
        const long MostHeadBytes = 10_000_000;
        var source = new MediaSource(bytes, limits);
        byte[] probe = new byte[ProbeBytes];
        int size = FindPacketSize(probe.AsSpan(0, bytes.ReadAt(0, probe)), out int offset);
        var demuxer = new TsDemuxer(source, size, offset);
        var streams = new List<TsStream>();
        var programs = new HashSet<int>();
        demuxer.Tables[0] = table =>
        {
            foreach (int pid in TsSections.ReadPrograms(table))
            {
                if (demuxer.Tables.ContainsKey(pid) || programs.Count == limits.MaxTracks)
                    continue;
                programs.Add(pid);
                demuxer.Tables[pid] = program => AddProgram(program, pid);
            }
        };
        long? first = null;
        var times = new Dictionary<int, long>();
        var packets = new List<TsStream.Packet>();
        while (demuxer.Position < MostHeadBytes && !(streams.Count > 0 && programs.Count == 0 && streams.TrueForAll(IsKnown)))
        {
            if (demuxer.Read(cancellationToken) is not { } piece)
                break;
            TsStream stream = streams.Find(one => one.Info.Pid == piece.Pid)!;
            if (piece.Time is { } time)
            {
                first ??= time;
                times.TryAdd(piece.Pid, first.Value + Difference(time, first.Value));
            }

            if (!stream.IsReady)
            {
                packets.Clear();
                stream.Add(piece.Time, piece.DecodeTime, piece.Data, packets);
            }
        }

        if (streams.Count == 0)
            throw new MalformedFileException("The transport stream does not tell which streams it has.");
        long start =
            times.Count > 0
                ? streams
                    .Where(IsKnown)
                    .Select(stream => times[stream.Info.Pid] + stream.Lead)
                    .DefaultIfEmpty(times.Values.Min())
                    .Min()
                : 0;
        foreach (int pid in demuxer.Tables.Keys)
            demuxer.Tables[pid] = static _ => { };
        foreach (TsStream stream in streams)
            stream.Reset();
        MediaTrack[] tracks = [.. streams.Select((stream, index) => Describe(stream, index, demuxer.Encrypted))];
        long end = FindEnd(source, demuxer, start, cancellationToken);
        demuxer.MoveTo(offset);
        return new TsReader(
            source,
            demuxer,
            [.. streams],
            tracks,
            start,
            end > 0 ? s_unit.ToTimeSpan(end) : null,
            (offset, size)
        );

        bool IsKnown(TsStream stream) => stream.IsReady && times.ContainsKey(stream.Info.Pid);

        void AddProgram(byte[] table, int pid)
        {
            if (!programs.Contains(pid) || TsSections.ReadProgram(table) is not { } infos)
                return;
            programs.Remove(pid);
            foreach (TsStreamInfo info in infos)
            {
                if (demuxer.Tables.ContainsKey(info.Pid) || !demuxer.Pids.Add(info.Pid))
                    continue;
                if (streams.Count == limits.MaxTracks)
                    throw new ImageLimitExceededException($"The media file has more than {limits.MaxTracks} tracks.");
                streams.Add(new TsStream(info));
            }
        }
    }

    private protected override void OnSelected()
    {
        for (int i = 0; i < _streams.Length; i++)
        {
            if (IsSelected(i))
                _demuxer.Pids.Add(_streams[i].Info.Pid);
            else
                _demuxer.Pids.Remove(_streams[i].Info.Pid);
        }
    }

    private protected override bool TryReadNext(out MediaPacket packet, CancellationToken cancellationToken)
    {
        while (_waiting.Count == 0 && !_isAtEnd)
        {
            _packets.Clear();
            if (_demuxer.Read(cancellationToken) is { } piece)
            {
                int track = Array.FindIndex(_streams, stream => stream.Info.Pid == piece.Pid);
                if (track == _lead && piece.Offset < _leadStart)
                    continue;
                (long? time, long? decoded) = Follow(track, piece.Time, piece.DecodeTime);
                _streams[track].Add(time, decoded, piece.Data, _packets);
                Deliver(track);
            }
            else
            {
                _isAtEnd = true;
                for (int i = 0; i < _streams.Length; i++)
                {
                    _packets.Clear();
                    _streams[i].Finish(_packets);
                    Deliver(i);
                }
            }
        }

        return _waiting.TryDequeue(out packet) || _filter.TryTakeLast(out packet);
    }

    private protected override void SeekTo(int lead, long time, CancellationToken cancellationToken)
    {
        _waiting.Clear();
        _isAtEnd = false;
        (_lead, _leadStart) = (-1, 0);
        _shifts.RemoveRange(1, _shifts.Count - 1);
        _parts.AsSpan().Clear();
        _lastTimes.AsSpan().Clear();
        _lastDecoded.AsSpan().Fill(long.MinValue);
        _latest = long.MinValue;
        foreach (TsStream stream in _streams)
            stream.Reset();
        _filter.Clear();
        int pid = _streams[lead].Info.Pid;
        var search = new TsDemuxer(_source, _packetSize, _firstPacket) { Pids = { pid } };
        long low = _firstPacket,
            high = _source.Length;
        while (high - low > BackBytes)
        {
            long middle = low + (high - low) / 2;
            search.MoveTo(middle);
            if (NextTime(search, high) is { } found && found <= time)
                low = middle;
            else
                high = middle;
        }

        (long Offset, long Time)? best = null;
        bool isFirst = true;
        for (long back = BackBytes; best is null; back *= 2)
        {
            long from = Math.Max(high - back, _firstPacket);
            search.MoveTo(from);
            while (search.Read(cancellationToken) is { } piece)
            {
                if (piece.Time is not { } raw || !_streams[lead].IsKey(piece.Data))
                {
                    if (best is not null && piece.Offset > high + BackBytes)
                        break;
                    continue;
                }

                long shown = ToOwn(raw);
                if (shown > time)
                {
                    // Of all pictures the first is taken when none is early enough.
                    if (from == _firstPacket)
                        best ??= (piece.Offset, shown);
                    break;
                }

                isFirst = best is null && from == _firstPacket;
                best = (piece.Offset, shown);
            }

            if (from == _firstPacket)
                break;
        }

        if (best is not { } key || isFirst)
        {
            _reference = _start;
            _demuxer.MoveTo(_firstPacket);
        }
        else
        {
            _reference = key.Time + _start;
            _demuxer.MoveTo(Math.Max(key.Offset - BackBytes, _firstPacket));
            for (int i = 0; i < _streams.Length; i++)
            {
                if (i != lead)
                    _filter.Begin(i, key.Time, false);
            }

            if (Tracks[lead].Kind == MediaKind.Video)
                (_lead, _leadStart) = (lead, key.Offset);
        }

        if (Tracks[lead].Kind != MediaKind.Video)
            _filter.Begin(lead, time, true);

        long? NextTime(TsDemuxer demuxer, long before)
        {
            while (demuxer.Read(cancellationToken) is { } piece && piece.Offset < before)
            {
                if (piece.Time is { } raw)
                    return ToOwn(raw);
            }

            return null;
        }
    }

    private void Deliver(int track)
    {
        foreach (TsStream.Packet one in _packets)
        {
            long decoded = one.DecodeTime;
            // Where two files meet, their sound can overlap, and the first pictures be decoded before the last ones.
            if (decoded < _lastDecoded[track] && _parts[track] > 0)
            {
                if (Tracks[track].Kind != MediaKind.Video || one.Time < _lastDecoded[track])
                    continue;
                decoded = _lastDecoded[track];
            }

            _lastDecoded[track] = decoded;
            var packet = new MediaPacket(track, one.Time - _start, decoded - _start, one.Duration, one.IsKey, one.Data)
            {
                Cut = one.Cut,
            };
            if (_filter.Passes(packet))
                _waiting.Enqueue(packet);
        }
    }

    // Times begin anew after 26 hours, so each is taken to be near the one before. When they go back, another file begins.
    private (long? Time, long? Decoded) Follow(int track, long? raw, long? rawDecoded)
    {
        const long MostBack = TsStream.UnitsPerSecond;
        if (raw is not { } time)
            return (null, null);
        _reference += Difference(time, _reference);
        long early = rawDecoded is { } decoded ? Math.Max(Difference(time, decoded), 0) : 0,
            own = _reference + _shifts[_parts[track]];
        if (_lastTimes[track] is { } last && own < last - MostBack)
        {
            if (++_parts[track] == _shifts.Count)
                _shifts.Add(_latest + _step - (_reference - early));
            own = _reference + _shifts[_parts[track]];
        }
        else if (own - _lastTimes[track] is > 0 and < MostBack and var step)
        {
            _step = step;
        }

        _lastTimes[track] = own;
        _latest = Math.Max(_latest, own);
        return (own, own - early);
    }

    // A time at any place of the file, which is taken to be of less than about 20 hours.
    private long ToOwn(long raw) => ToOwn(raw, _start);

    private static long ToOwn(long raw, long start)
    {
        const long Before = Wrap / 4;
        long own = (raw - start) % Wrap;
        if (own < 0)
            own += Wrap;
        return own >= Wrap - Before ? own - Wrap : own;
    }

    private static long Difference(long raw, long reference)
    {
        long difference = (raw - reference) % Wrap;
        if (difference < 0)
            difference += Wrap;
        return difference >= Wrap / 2 ? difference - Wrap : difference;
    }

    private static MediaTrack Describe(TsStream stream, int index, HashSet<int> encrypted) =>
        new()
        {
            Index = index,
            Id = stream.Info.Pid,
            Kind = stream.Info.Kind,
            Codec = stream.Info.Codec,
            CodecData = stream.CodecData,
            TimeBase = s_unit,
            Width = stream.Width,
            Height = stream.Height,
            SampleRate = stream.SampleRate,
            Channels = stream.Channels,
            Language = stream.Info.Language,
            IsEncrypted = encrypted.Contains(stream.Info.Pid),
        };

    // The latest time in the last part of the file.
    private static long FindEnd(MediaSource source, TsDemuxer demuxer, long start, CancellationToken cancellationToken)
    {
        const int EndBytes = 1 << 21;
        long end = 0;
        demuxer.MoveTo(source.Length - EndBytes);
        while (demuxer.Read(cancellationToken) is { } piece)
        {
            if (piece.Time is { } time)
                end = Math.Max(end, ToOwn(time, start));
        }

        return end;
    }
}
