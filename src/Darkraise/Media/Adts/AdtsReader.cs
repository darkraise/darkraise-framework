using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Media.Codecs;

namespace Darkraise.Media.Adts;

/// <summary>Reads files that are nothing but frames of AAC, each behind a header.</summary>
internal sealed class AdtsReader : MediaReader
{
    // Every so many frames the place of one is kept.
    private const int MarkEvery = 64;

    private readonly MediaSource _source;
    private readonly List<long> _marks;
    private readonly long _end;
    private byte[] _told;
    private long _at;
    private long _time;

    private AdtsReader(MediaSource source, MediaTrack track, List<long> marks, long end)
        : base(MediaFormat.Adts, [track], track.TimeBase.ToTimeSpan(track.Duration ?? 0)) =>
        (_source, _marks, _told, _end, _at) = (source, marks, track.CodecData.ToArray(), end, marks[0]);

    /// <summary>Whether frames of AAC stand at the start of a file, behind a tag at most.</summary>
    internal static bool Is(IByteSource bytes)
    {
        const int Wanted = 3;
        Span<byte> data = stackalloc byte[AdtsHeader.Length];
        long at = Id3v2.LengthOf(bytes);
        for (int i = 0; i < Wanted; i++)
        {
            int count = bytes.ReadAt(at, data);
            if (AdtsHeader.Read(data[..count]) is not { } header)
                return i > 0 && count == 0;
            at += header.FrameLength;
        }

        return true;
    }

    internal static AdtsReader Open(IByteSource bytes, MediaLimits limits, CancellationToken cancellationToken)
    {
        var source = new MediaSource(bytes, limits);
        long start = Id3v2.LengthOf(bytes),
            at = start,
            frames = 0;
        byte[] first = [],
            told = [];
        var marks = new List<long>();
        // Nothing but the frames tells how long the file is.
        while (TryFind(source, ref at, source.Length, told, out AdtsHeader header, cancellationToken))
        {
            told = header.Config;
            if (frames == 0)
                first = told;
            else if (AacConfig.Read(told).SampleRate != AacConfig.Read(first).SampleRate)
                throw new UnsupportedFormatException("The AAC file changes its sample rate, which is not supported.");
            if (frames++ % MarkEvery == 0)
            {
                source.Charge(sizeof(long));
                marks.Add(at);
            }

            at += header.FrameLength;
        }

        if (marks.Count == 0)
            throw new MalformedFileException("The media file is damaged: it has no whole frame of AAC.");
        AacConfig config = AacConfig.Read(first);
        var track = new MediaTrack
        {
            Kind = MediaKind.Audio,
            Codec = MediaCodecs.Aac,
            CodecData = first,
            TimeBase = MediaTimeBase.PerSecond(config.SampleRate),
            SampleRate = config.SampleRate,
            Channels = config.Channels,
            Duration = frames * AacConfig.SamplesPerPacket,
        };
        return new AdtsReader(source, track, marks, source.Length);
    }

    private protected override bool TryReadNext(out MediaPacket packet, CancellationToken cancellationToken)
    {
        packet = default;
        if (!IsSelected(0) || !TryFind(_source, ref _at, _end, _told, out AdtsHeader header, cancellationToken))
            return false;
        byte[] data = _source.ReadPacketNear(_at + header.HeaderLength, header.FrameLength - header.HeaderLength);
        packet = new MediaPacket(0, _time, _time, AacConfig.SamplesPerPacket, true, data);
        if (!header.Config.AsSpan().SequenceEqual(_told))
            packet = packet with { CodecData = _told = header.Config };
        _at += header.FrameLength;
        _time += AacConfig.SamplesPerPacket;
        return true;
    }

    private protected override void SeekTo(int lead, long time, CancellationToken cancellationToken)
    {
        long frame = Math.Clamp(time / AacConfig.SamplesPerPacket, 0, Tracks[0].Duration!.Value / AacConfig.SamplesPerPacket - 1),
            now = frame / MarkEvery * MarkEvery;
        _at = _marks[(int)(frame / MarkEvery)];
        byte[] told = _told;
        for (; now < frame && TryFind(_source, ref _at, _end, told, out AdtsHeader header, cancellationToken); now++)
            (_at, told) = (_at + header.FrameLength, header.Config);
        _time = now * AacConfig.SamplesPerPacket;
    }

    // Finds the frame at a place, or the next behind it; false when none is whole. What was told of the sound before is empty at first.
    private static bool TryFind(
        MediaSource source,
        ref long at,
        long end,
        byte[] told,
        out AdtsHeader header,
        CancellationToken cancellationToken
    )
    {
        long expected = at;
        for (; at + AdtsHeader.Length <= end; at++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (ReadHeader(source, at) is not { } found)
                continue;
            long next = at + found.FrameLength;
            bool isSame = found.Config.AsSpan().SequenceEqual(told);
            // Bytes that look like a header may be anything, unless they are where one is expected or another like them follows.
            if (
                next > end
                || !(at == expected && isSame)
                    && next != end
                    && (ReadHeader(source, next) is not { } other || !other.Config.AsSpan().SequenceEqual(found.Config))
            )
                continue;
            if (found.Blocks > 1)
                throw new UnsupportedFormatException(
                    "The AAC file has more than one packet behind a header, which is not supported."
                );
            header = found;
            return true;
        }

        header = default;
        return false;
    }

    private static AdtsHeader? ReadHeader(MediaSource source, long at)
    {
        Span<byte> data = stackalloc byte[AdtsHeader.Length];
        return AdtsHeader.Read(data[..source.ReadNear(at, data)]);
    }
}
