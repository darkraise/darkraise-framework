using Darkraise.Media.Codecs;
using Darkraise.Media.Mp4;
using Darkraise.Media.MpegTs;

namespace Darkraise.Media.Streaming;

/// <summary>A piece of a track that a player loads at once.</summary>
/// <param name="Start">When the first of it is shown, in the unit of the track.</param>
/// <param name="End">When the last of it has been shown.</param>
/// <param name="Offset">Where it begins in its file.</param>
/// <param name="Size">Its bytes.</param>
internal readonly record struct Segment(long Start, long End, long Offset, long Size);

/// <summary>Writes the segments of one track.</summary>
internal sealed class SegmentWriter : IDisposable
{
    // Of a long segment not more than this waits.
    private const int MostWaiting = 1 << 24;

    // What a packet costs besides its data.
    private const int Overhead = 128;

    private static readonly TimeSpan s_picture = TimeSpan.FromSeconds(0.04);

    private readonly SegmentStream _output;
    private readonly SegmentGrid _grid;
    private readonly MediaWriter _writer;
    private readonly SampleClock? _clock;
    private readonly List<Segment> _segments = [];
    private readonly bool _isSingleFile;
    private long _start = long.MaxValue;
    private long _end = long.MinValue;
    private long _offset;
    private long _last;
    private long _waiting;
    private long _count;
    private bool _isBegun;
    private bool _isOpen;

    internal SegmentWriter(
        string id,
        int source,
        MediaTrack track,
        SegmentGrid grid,
        StreamPackageOptions options,
        Func<string, Stream> create
    )
    {
        (Id, Source, Track, _grid, _isSingleFile) = (id, source, track, grid, options.IsSingleFile);
        _output = new SegmentStream(create);
        _writer =
            options.Format == MediaFormat.Mp4
                ? new Mp4Writer(_output, new MediaWriteOptions { IsFragmented = true, FragmentDuration = TimeSpan.MaxValue })
                : new TsWriter(_output);
        _writer.AddTrack(track);
        _clock = track.Kind == MediaKind.Audio && track.SampleRate > 0 ? new SampleClock(track) : null;
        TimeBase = _clock is null ? track.TimeBase : MediaTimeBase.PerSecond(track.SampleRate);
    }

    internal string Id { get; }

    internal int Source { get; }

    internal MediaTrack Track { get; private set; }

    /// <summary>The unit of the times of the segments.</summary>
    internal MediaTimeBase TimeBase { get; }

    internal IReadOnlyList<Segment> Segments => _segments;

    /// <summary>The bytes that stand before all segments; 0 for transport streams.</summary>
    internal long HeadSize { get; private set; }

    /// <summary>Whether each segment can be decoded alone: it begins with a key, and no picture behind that is shown before it.</summary>
    internal bool IsClosed { get; private set; } = true;

    internal long PictureCount => _count;

    private string Extension => _writer.Format == MediaFormat.Mp4 ? "mp4" : "ts";

    /// <summary>The file with what stands before all segments.</summary>
    internal string HeadName => _isSingleFile ? $"{Id}.{Extension}" : $"{Id}/init.mp4";

    /// <summary>The file of a segment.</summary>
    internal string NameOf(string number) =>
        _isSingleFile ? $"{Id}.{Extension}"
        : _writer.Format == MediaFormat.Mp4 ? $"{Id}/{number}.m4s"
        : $"{Id}/{number}.ts";

    internal void Write(MediaPacket packet)
    {
        (long time, long duration) = _clock?.Next(packet) ?? (packet.Time, packet.Duration);
        // A segment of nothing but such sound would play nothing.
        if (_clock is { IsUnheard: true })
            return;
        long place = _clock is null ? packet.DecodeTime : time;
        if (duration == 0 && _count > 0)
            duration = Math.Max(place - _last, 0);
        _last = place;
        // Sound goes to the segment that has the most of it.
        bool canBegin = Track.Kind != MediaKind.Video || packet.IsKey,
            isNext = canBegin && _grid.IsNext(TimeBase.ToTimeSpan(Track.Kind == MediaKind.Video ? time : time + duration / 2));
        // The last packet of an MP4 segment lasts until this one is decoded, so the writer has to know it before the segment ends.
        var file = _writer as Mp4Writer;
        file?.Write(packet with { Track = 0 });
        if (_isBegun && isNext)
            End(false);
        if (!_isBegun)
            Begin();
        if (file is null)
            _writer.Write(packet with { Track = 0 });
        _count++;
        // A recording can also begin within a group of pictures.
        if (_start == long.MaxValue ? !canBegin : time < _start)
            IsClosed = false;
        (_start, _end) = (Math.Min(_start, time), Math.Max(_end, time + duration));
        _waiting += packet.Data.Length + Overhead;
        if (_waiting > MostWaiting)
            Flush(false);
    }

    internal void Finish()
    {
        // One picture that nobody told the duration of.
        if (_count == 1)
            _end = Math.Max(_end, _start + Math.Max(TimeBase.FromTimeSpan(s_picture), 1));
        if (_isBegun)
            End(true);
        _output.End();
    }

    private void Begin()
    {
        _isBegun = true;
        if (_writer is TsWriter stream)
        {
            OpenNext();
            stream.BeginSegment();
        }
    }

    private void OpenNext()
    {
        if (_isSingleFile && (_segments.Count > 0 || HeadSize > 0))
        {
            _offset = _output.Written;
            return;
        }

        _output.Open(NameOf((_segments.Count + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        _offset = 0;
    }

    // Fragments need not begin with a picture that can be decoded alone, only segments.
    private void Flush(bool isLast)
    {
        _waiting = 0;
        if (_writer is not Mp4Writer file)
            return;
        if (HeadSize == 0)
        {
            _output.Open(HeadName);
            file.WriteHead();
            HeadSize = _output.Written;
            if (file.CodecDataOf(0) is { IsEmpty: false } data)
                Track = Track with { CodecData = data };
        }

        if (!_isOpen)
            OpenNext();
        _isOpen = true;
        file.WriteFragment(isLast);
    }

    private void End(bool isLast)
    {
        if (_writer is TsWriter stream)
            stream.EndSegment();
        else
            Flush(isLast);
        _isOpen = _isBegun = false;
        _segments.Add(new Segment(_start, _end, _offset, _output.Written - _offset));
        (_start, _end, _waiting) = (long.MaxValue, long.MinValue, 0);
    }

    public void Dispose()
    {
        _writer.Dispose();
        _output.Dispose();
    }
}
