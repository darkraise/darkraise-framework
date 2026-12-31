using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Media.Codecs;

namespace Darkraise.Media.Ivf;

/// <summary>Reads IVF files: a head, and each picture behind its length and its time.</summary>
internal sealed class IvfReader : MediaReader
{
    private const int HeadLength = 32;
    private const int FrameHead = 12;

    private readonly MediaSource _source;
    private readonly long _start;
    private long _at;
    private long _duration;

    private IvfReader(MediaSource source, MediaTrack track, long start)
        : base(MediaFormat.Ivf, [track], track.Duration is { } duration ? track.TimeBase.ToTimeSpan(duration) : null) =>
        (_source, _start, _at) = (source, start, start);

    internal static IvfReader Open(IByteSource bytes, MediaLimits limits)
    {
        var source = new MediaSource(bytes, limits);
        byte[] head = source.ReadKept(0, HeadLength, "its start");
        int start = BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(6)),
            rate = BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(16)),
            scale = BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(20)),
            frames = BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(24));
        if (rate <= 0 || scale <= 0)
            throw new MalformedFileException("The media file is damaged: the IVF file has no unit of time.");
        string name = Encoding.Latin1.GetString(head, 8, 4);
        var track = new MediaTrack
        {
            Kind = MediaKind.Video,
            Codec = name switch
            {
                "VP80" => MediaCodecs.Vp8,
                "VP90" => MediaCodecs.Vp9,
                "AV01" => MediaCodecs.Av1,
                // Their units stand behind start codes, not behind lengths.
                "H264" => "h264_annexb",
                "HEVC" => "hevc_annexb",
                _ => name.Trim().ToLowerInvariant(),
            },
            TimeBase = new MediaTimeBase(scale, rate),
            Width = BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(12)),
            Height = BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(14)),
        };
        var reader = new IvfReader(source, track, Math.Max(start, HeadLength));
        // The head tells the number of pictures, and the first of them how long each lasts.
        if (frames > 0 && reader.TryReadNext(out MediaPacket one, default))
            track = track with { Duration = frames * Math.Max(one.Duration, 1) };
        (reader._at, reader._duration) = (reader._start, 0);
        if (
            track.Codec is MediaCodecs.Av1 or MediaCodecs.Vp9
            && reader.TryReadNext(out MediaPacket first, default)
            && first.IsKey
        )
        {
            byte[] data =
                track.Codec == MediaCodecs.Av1
                    ? Av1Config.Describe(first.Data.Span)?.Data ?? []
                    : VpxConfig.Create(first.Data.Span, true, (long)track.Width * track.Height, 0);
            track = track with { CodecData = data };
        }

        return new IvfReader(source, track, reader._start);
    }

    private protected override bool TryReadNext(out MediaPacket packet, CancellationToken cancellationToken)
    {
        packet = default;
        if (!IsSelected(0) || ReadHead(_at) is not { } head)
            return false;
        ReadOnlyMemory<byte> data = _source.ReadPacket(_at + FrameHead, head.Length);
        _at += FrameHead + head.Length;
        bool isKey = true;
        switch (Tracks[0].Codec)
        {
            case MediaCodecs.Av1:
                data = Av1Config.WithoutDelimiter(data);
                isKey = Av1Config.IsKey(data.Span);
                break;
            case MediaCodecs.Vp8:
                isKey = VpxConfig.IsKeyVp8(data.Span);
                break;
            case MediaCodecs.Vp9:
                isKey = VpxConfig.IsKeyVp9(data.Span);
                break;
        }

        // Only the next picture tells how long this one is shown.
        if (ReadHead(_at) is { } next && next.Time > head.Time)
            _duration = next.Time - head.Time;
        packet = new MediaPacket(0, head.Time, head.Time, _duration, isKey, data);
        return true;
    }

    private protected override void SeekTo(int lead, long time, CancellationToken cancellationToken)
    {
        // Nothing in the file tells where pictures are, so it is gone through.
        long best = _start;
        _at = _start;
        for (long at = _at; TryReadNext(out MediaPacket packet, cancellationToken) && packet.Time <= time; at = _at)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (packet.IsKey)
                best = at;
        }

        _at = best;
    }

    private (long Length, long Time)? ReadHead(long at)
    {
        Span<byte> head = stackalloc byte[FrameHead];
        return _source.Bytes.ReadAt(at, head) < FrameHead
            ? null
            : (BinaryPrimitives.ReadUInt32LittleEndian(head), BinaryPrimitives.ReadInt64LittleEndian(head[4..]));
    }
}
