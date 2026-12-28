using Darkraise.Media.Codecs;

namespace Darkraise.Media.MpegTs;

/// <summary>Makes packets of the pieces of a stream, and finds what a decoder needs first.</summary>
internal sealed class TsStream(TsStreamInfo info)
{
    internal const int UnitsPerSecond = 90_000;

    /// <summary>A packet, whose times still are those of the transport stream.</summary>
    internal readonly record struct Packet(long Time, long DecodeTime, long Duration, bool IsKey, ReadOnlyMemory<byte> Data);

    /// <summary>How much of the first packets is not heard.</summary>
    internal long Lead { get; private set; }

    private readonly List<byte[]> _videoSets = [];
    private readonly List<byte[]> _sequenceSets = [];
    private readonly List<byte[]> _pictureSets = [];

    // Of sound that is cut anywhere: what is left, and when its next frame is heard.
    private byte[] _left = [];
    private long _base;
    private long _samples;
    private bool _hasTime;

    internal TsStreamInfo Info => info;

    /// <summary>Whether it is known what a decoder needs.</summary>
    internal bool IsReady { get; private set; } =
        info.Kind is not (MediaKind.Video or MediaKind.Audio) || info.Codec is "aac_latm" or "dts" or "truehd";

    internal ReadOnlyMemory<byte> CodecData { get; private set; }

    internal int Width { get; private set; }

    internal int Height { get; private set; }

    internal int SampleRate { get; private set; }

    internal int Channels { get; private set; }

    /// <summary>Forgets what came before, behind a place that was sought.</summary>
    internal void Reset() => (_left, _hasTime) = ([], false);

    /// <summary>Whether decoding can begin with a piece.</summary>
    internal bool IsKey(ReadOnlySpan<byte> data) =>
        info.Codec switch
        {
            MediaCodecs.H264 => IsKeyH264(data, NalUnits.Find(data)),
            MediaCodecs.Hevc => IsKeyHevc(data, NalUnits.Find(data)),
            MediaCodecs.Mpeg2 => FindStart(data, 0) is >= 0 and var at && at + 5 < data.Length && (data[at + 5] >> 3 & 7) == 1,
            MediaCodecs.Mpeg4 => FindStart(data, 0xB6) is >= 0 and var at && at + 4 < data.Length && data[at + 4] >> 6 == 0,
            _ => true,
        };

    /// <summary>Takes the next piece, whose times have been made to go on.</summary>
    internal void Add(long? time, long? decodeTime, byte[] data, List<Packet> packets)
    {
        switch (info.Codec)
        {
            case MediaCodecs.H264 or MediaCodecs.Hevc:
                AddUnits(time, decodeTime, data, packets);
                break;
            case MediaCodecs.Aac or MediaCodecs.Mp3 or MediaCodecs.Ac3 or MediaCodecs.Eac3:
                AddSound(time, data, packets);
                break;
            case MediaCodecs.Opus:
                AddOpus(time, data, packets);
                break;
            default:
                if (time is not { } shown)
                    break;
                if (info.Kind == MediaKind.Video && !IsReady)
                    DescribeOldVideo(data);
                packets.Add(new Packet(shown, decodeTime ?? shown, 0, IsKey(data), data));
                break;
        }
    }

    /// <summary>The frame of sound that is left at the end of the file.</summary>
    internal void Finish(List<Packet> packets)
    {
        if (info.Codec == MediaCodecs.Eac3)
            TakeFrames(packets, true);
    }

    private void AddUnits(long? time, long? decodeTime, byte[] data, List<Packet> packets)
    {
        if (time is not { } shown)
            return;
        bool isHevc = info.Codec == MediaCodecs.Hevc;
        List<Range> units = NalUnits.Find(data);
        bool isKey = isHevc ? IsKeyHevc(data, units) : IsKeyH264(data, units);
        if (!IsReady)
            Describe(data, units, isHevc);
        units.RemoveAll(unit =>
            isHevc
                ? HevcConfig.KindOf(data[unit.Start]) == HevcConfig.Delimiter
                : H264Config.KindOf(data[unit.Start]) == H264Config.Delimiter
        );
        if (units.Count > 0)
            packets.Add(new Packet(shown, decodeTime ?? shown, 0, isKey, NalUnits.Join(data, units)));
    }

    private void Describe(byte[] data, List<Range> units, bool isHevc)
    {
        foreach (Range unit in units)
        {
            byte[] one = data[unit];
            List<byte[]>? sets = isHevc
                ? HevcConfig.KindOf(one[0]) switch
                {
                    HevcConfig.VideoSet => _videoSets,
                    HevcConfig.SequenceSet => _sequenceSets,
                    HevcConfig.PictureSet => _pictureSets,
                    _ => null,
                }
                : H264Config.KindOf(one[0]) switch
                {
                    H264Config.SequenceSet => _sequenceSets,
                    H264Config.PictureSet => _pictureSets,
                    _ => null,
                };
            const int MostSets = 31;
            if (
                sets is not null
                && sets.Count < MostSets
                && one.Length is > 3 and <= ushort.MaxValue
                && !sets.Exists(set => set.AsSpan().SequenceEqual(one))
            )
                sets.Add(one);
        }

        if (_sequenceSets.Count == 0 || _pictureSets.Count == 0)
            return;
        if (isHevc)
        {
            if (HevcConfig.Create(_videoSets, _sequenceSets, _pictureSets) is not { } config)
                return;
            HevcConfig.Sequence sequence = HevcConfig.ReadSequence(_sequenceSets[0])!;
            (CodecData, Width, Height) = (config, sequence.Width, sequence.Height);
        }
        else
        {
            if (H264Config.ReadSequence(_sequenceSets[0]) is not { } sequence)
                return;
            CodecData = H264Config.Create(_sequenceSets, _pictureSets);
            (Width, Height) = (sequence.Width, sequence.Height);
        }

        IsReady = true;
    }

    private static bool IsKeyH264(ReadOnlySpan<byte> data, List<Range> units)
    {
        const int Information = 6,
            RecoveryPoint = 6;
        foreach (Range unit in units)
        {
            ReadOnlySpan<byte> one = data[unit];
            int kind = H264Config.KindOf(one[0]);
            // Streams for broadcasting have such points, at which decoding can begin, in place of key pictures.
            if (kind == H264Config.KeySlice || (kind == Information && one.Length > 1 && one[1] == RecoveryPoint))
                return true;
        }

        return false;
    }

    private static bool IsKeyHevc(ReadOnlySpan<byte> data, List<Range> units)
    {
        foreach (Range unit in units)
        {
            if (HevcConfig.IsKeySlice(HevcConfig.KindOf(data[unit][0])))
                return true;
        }

        return false;
    }

    // Finds a start code with a number behind it.
    private static int FindStart(ReadOnlySpan<byte> data, byte code) => data.IndexOf((ReadOnlySpan<byte>)[0, 0, 1, code]);

    private void DescribeOldVideo(byte[] data)
    {
        if (info.Codec == MediaCodecs.Mpeg2)
        {
            int at = FindStart(data, 0xB3);
            if (at < 0 || at + 7 > data.Length)
                return;
            Width = data[at + 4] << 4 | data[at + 5] >> 4;
            Height = (data[at + 5] & 15) << 8 | data[at + 6];
            IsReady = true;
            return;
        }

        int picture = FindStart(data, 0xB6),
            group = FindStart(data, 0xB3),
            end = group >= 0 && group < picture ? group : picture;
        if (end <= 0)
            return;
        CodecData = data.AsMemory(0, end);
        (Width, Height) = Mpeg4Config.SizeOf(CodecData.Span);
        IsReady = Width > 0;
    }

    private readonly record struct Frame(
        int Length,
        int Samples,
        int SampleRate,
        int Channels,
        int Skip,
        bool IsDependent,
        byte[]? Config
    );

    private Frame? ReadFrame(ReadOnlySpan<byte> data)
    {
        const int AacSamples = 1024;
        switch (info.Codec)
        {
            case MediaCodecs.Aac:
                if (AdtsHeader.Read(data) is not { } adts)
                    return null;
                AacConfig config = AacConfig.Read(adts.Config);
                return new Frame(
                    adts.FrameLength,
                    AacSamples * adts.Blocks,
                    config.SampleRate,
                    config.Channels,
                    adts.HeaderLength,
                    false,
                    adts.Config
                );
            case MediaCodecs.Mp3:
                return MpegAudioHeader.Read(data) is { } mpeg
                    ? new Frame(mpeg.Length, mpeg.Samples, mpeg.SampleRate, mpeg.Channels, 0, false, null)
                    : null;
            default:
                return Ac3Header.Read(data) is { } ac3
                    ? new Frame(ac3.Length, ac3.Samples, ac3.SampleRate, ac3.Channels, 0, ac3.IsDependent, null)
                    : null;
        }
    }

    // Frames may begin in one piece and end in the next. The time of a piece is that of the first frame that begins in it.
    private void AddSound(long? time, byte[] data, List<Packet> packets)
    {
        int before = _left.Length;
        _left = [.. _left, .. data];
        if (before > 0)
            TakeFrames(packets, false, before);
        if (time is { } shown)
            (_base, _samples, _hasTime) = (shown, 0, true);
        TakeFrames(packets, false);
    }

    // Takes the frames that begin before some place.
    private void TakeFrames(List<Packet> packets, bool isEnd, int before = int.MaxValue)
    {
        const int HeadLength = 9,
            MostDependent = 8;
        int at = 0;
        while (at < before && _left.Length - at >= (isEnd ? 1 : HeadLength))
        {
            if (ReadFrame(_left.AsSpan(at)) is not { } frame || frame.Length <= frame.Skip)
            {
                at++;
                continue;
            }

            int end = at + frame.Length;
            // What adds channels to a frame belongs to it, so the start of the next has to be seen.
            bool isWhole = info.Codec != MediaCodecs.Eac3;
            for (int added = 0; !isWhole && _left.Length - end >= HeadLength; added++)
            {
                if (added < MostDependent && ReadFrame(_left.AsSpan(end)) is { IsDependent: true } more)
                    end += more.Length;
                else
                    isWhole = true;
            }

            if (end > _left.Length || (!isWhole && !isEnd))
                break;
            if (!IsReady)
            {
                (SampleRate, Channels, CodecData, IsReady) = (frame.SampleRate, frame.Channels, frame.Config, true);
            }

            if (_hasTime)
            {
                MediaTimeBase own = MediaTimeBase.PerSecond(frame.SampleRate),
                    unit = MediaTimeBase.PerSecond(UnitsPerSecond);
                long start = _base + MediaTimeBase.Scale(_samples, own, unit),
                    next = _base + MediaTimeBase.Scale(_samples + frame.Samples, own, unit);
                packets.Add(new Packet(start, start, next - start, true, _left.AsMemory((at + frame.Skip)..end)));
                _samples += frame.Samples;
            }

            at = end;
        }

        _left = _left[Math.Min(at, _left.Length)..];
    }

    // Each packet stands behind a head that tells its length (ETSI TS 101 154 and the mapping of Opus for transport streams).
    private void AddOpus(long? time, byte[] data, List<Packet> packets)
    {
        if (time is { } shown)
            (_base, _samples, _hasTime) = (shown, 0, true);
        for (int at = 0; _hasTime && at + 2 <= data.Length; )
        {
            if ((data[at] << 8 | data[at + 1]) >> 5 != 0x3FF)
                return;
            int flags = data[at + 1],
                length = 0;
            byte part;
            at += 2;
            do
            {
                if (at == data.Length)
                    return;
                length += part = data[at++];
            } while (part == 255);
            int trim = (flags & 0x10) != 0 && at + 2 <= data.Length ? (data[at] << 8 | data[at + 1]) & 0x1FFF : 0;
            at += ((flags & 0x10) != 0 ? 2 : 0) + ((flags & 8) != 0 ? 2 : 0);
            if (!IsReady)
                DescribeOpus(trim);
            if ((flags & 4) != 0)
                at += at < data.Length ? 1 + data[at] : 1;
            if (length > data.Length - at)
                return;
            ReadOnlyMemory<byte> packet = data.AsMemory(at, length);
            int samples = OpusConfig.SamplesOf(packet.Span);
            long start = _base + _samples * UnitsPerSecond / OpusConfig.SampleRate;
            _samples += samples;
            packets.Add(
                new Packet(start, start, _base + _samples * UnitsPerSecond / OpusConfig.SampleRate - start, true, packet)
            );
            at += length;
        }
    }

    private void DescribeOpus(int trim)
    {
        const int MostChannels = 8;
        int channels = info.OpusChannels;
        IsReady = true;
        SampleRate = OpusConfig.SampleRate;
        // 0 is two channels in one stream each.
        if (channels is < 0 or > MostChannels)
            return;
        Channels = channels == 0 ? 2 : channels;
        CodecData = OpusConfig.Create(Channels, trim, channels == 0);
        Lead = (long)trim * UnitsPerSecond / SampleRate;
    }
}
