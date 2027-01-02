using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Media.Codecs;

namespace Darkraise.Media.Matroska;

/// <summary>What the reader has to know about a track of a Matroska file.</summary>
internal sealed class MatroskaTrack
{
    private const int NanosecondsPerSecond = 1_000_000_000;

    private readonly List<(long Order, long Scope, long Algorithm, byte[] Settings)> _encodings = [];
    private long _frameNanoseconds;
    private long _delayNanoseconds;
    private PacketSamples? _samples;
    private bool _hasCueHead;

    internal required MediaTrack Track { get; init; }

    /// <summary>The number that blocks call it by.</summary>
    internal long Number => Track.Id;

    /// <summary>By how much the times in the file are later than those of the track.</summary>
    internal long Delay => ToUnits(_delayNanoseconds);

    /// <summary>Whether pictures can be shown in another order than they are decoded.</summary>
    internal bool IsReordered => Track.Codec is MediaCodecs.H264 or MediaCodecs.Hevc or MediaCodecs.Mpeg4 or MediaCodecs.Mpeg2;

    internal static MediaTimeBase UnitOf(long timestampScale)
    {
        long common = (long)System.Numerics.BigInteger.GreatestCommonDivisor(timestampScale, NanosecondsPerSecond);
        return new MediaTimeBase((int)(timestampScale / common), (int)(NanosecondsPerSecond / common));
    }

    /// <summary>Reads a <c>TrackEntry</c>.</summary>
    internal static MatroskaTrack Read(ReadOnlySpan<byte> entry, int index, MediaTimeBase unit, MediaLimits limits)
    {
        long number = 0,
            type = 0,
            frame = 0,
            delay = 0,
            width = 0,
            height = 0,
            channels = 1,
            bits = 0;
        double rate = 8000,
            roll = 0;
        bool isDefault = true,
            isEncrypted = false;
        string codec = "",
            language = "eng",
            tag = "",
            name = "";
        byte[] data = [];
        MediaColor? color = null;
        var encodings = new List<(long, long, long, byte[])>();
        var elements = new Ebml(entry);
        while (elements.TryRead(out uint id, out ReadOnlySpan<byte> value))
        {
            switch (id)
            {
                case MatroskaIds.TrackNumber:
                    number = Ebml.ToNumber(value);
                    break;
                case MatroskaIds.TrackType:
                    type = Ebml.ToNumber(value);
                    break;
                case MatroskaIds.FlagDefault:
                    isDefault = Ebml.ToNumber(value) != 0;
                    break;
                case MatroskaIds.DefaultDuration:
                    frame = Ebml.ToNumber(value);
                    break;
                case MatroskaIds.CodecDelay:
                    delay = Ebml.ToNumber(value);
                    break;
                case MatroskaIds.Name:
                    name = Ebml.ToText(value);
                    break;
                case MatroskaIds.Language:
                    language = Ebml.ToText(value);
                    break;
                case MatroskaIds.LanguageTag:
                    tag = Ebml.ToText(value);
                    break;
                case MatroskaIds.CodecId:
                    codec = Ebml.ToText(value);
                    break;
                case MatroskaIds.CodecPrivate:
                    data = value.ToArray();
                    break;
                case MatroskaIds.Video:
                    var video = new Ebml(value);
                    while (video.TryRead(out uint inner, out ReadOnlySpan<byte> part))
                    {
                        if (inner == MatroskaIds.PixelWidth)
                            width = Ebml.ToNumber(part);
                        else if (inner == MatroskaIds.PixelHeight)
                            height = Ebml.ToNumber(part);
                        else if (inner == MatroskaIds.Projection)
                            roll = ReadRoll(part);
                        else if (inner == MatroskaIds.Color)
                            color = ReadColor(part);
                    }

                    break;
                case MatroskaIds.Audio:
                    var audio = new Ebml(value);
                    double played = 0;
                    while (audio.TryRead(out uint inner, out ReadOnlySpan<byte> part))
                    {
                        if (inner == MatroskaIds.SamplingFrequency)
                            rate = Ebml.ToDouble(part);
                        else if (inner == MatroskaIds.OutputSamplingFrequency)
                            played = Ebml.ToDouble(part);
                        else if (inner == MatroskaIds.Channels)
                            channels = Ebml.ToNumber(part);
                        else if (inner == MatroskaIds.BitDepth)
                            bits = Ebml.ToNumber(part);
                    }

                    if (played > 0)
                        rate = played;
                    break;
                case MatroskaIds.ContentEncodings:
                    ReadEncodings(value, encodings, ref isEncrypted);
                    break;
            }
        }

        MediaKind kind = type switch
        {
            1 => MediaKind.Video,
            2 => MediaKind.Audio,
            17 => MediaKind.Text,
            _ => MediaKind.Other,
        };
        string known = tag.Length > 0 ? tag : language;
        var track = new MediaTrack
        {
            Index = index,
            Id = number,
            Kind = kind,
            Codec = codec,
            TimeBase = unit,
            Language = known is "und" or "" ? null : known,
            Name = name.Length > 0 ? name : null,
            IsDefault = isDefault,
            IsEncrypted = isEncrypted,
        };
        if (kind == MediaKind.Video)
        {
            int quarters = (int)Math.Round(double.IsFinite(roll) ? roll % 360 / 90 : 0);
            track = track with
            {
                Width = ToInt(width),
                Height = ToInt(height),
                Rotation = (8 - quarters) % 4 * 90,
                Color = color,
            };
        }
        else if (kind == MediaKind.Audio)
        {
            track = track with
            {
                SampleRate = rate is > 0 and < int.MaxValue ? (int)Math.Round(rate) : 0,
                Channels = ToInt(channels),
            };
        }

        var result = new MatroskaTrack
        {
            Track = track,
            _frameNanoseconds = frame,
            _delayNanoseconds = delay,
        };
        result._encodings.AddRange(encodings.OrderByDescending(encoding => encoding.Item1));
        long left = limits.MaxPacketBytes;
        data = result.Decode(data, true, limits, ref left).ToArray();
        return new MatroskaTrack
        {
            Track = AddCodec(track, data, ToInt(bits)),
            _frameNanoseconds = frame,
            _delayNanoseconds = delay,
            _hasCueHead = codec.StartsWith("D_WEBVTT/", StringComparison.Ordinal),
        }.With(result._encodings);
    }

    /// <summary>Undoes what was done to a block or to the data of the codec to make it smaller.</summary>
    internal ReadOnlyMemory<byte> Decode(ReadOnlyMemory<byte> data, bool isPrivate, MediaLimits limits, ref long left)
    {
        const int Zlib = 0,
            Strip = 3;
        if (data.IsEmpty && isPrivate)
            return data;
        foreach ((_, long scope, long algorithm, byte[] settings) in _encodings)
        {
            if ((scope & (isPrivate ? 2 : 1)) == 0)
                continue;
            if (algorithm == Strip)
            {
                if ((long)settings.Length + data.Length > left)
                    throw TooLong(limits);
                data = (byte[])[.. settings, .. data.Span];
            }
            else if (algorithm == Zlib)
                data = Inflate(data, limits, left);
            else
                throw new UnsupportedFormatException(
                    "A track of the Matroska file is compressed in a way that is not supported."
                );
        }

        left -= data.Length;
        if (left < 0)
            throw TooLong(limits);

        // WebM has the name and the place of a cue in two lines before its text.
        for (int i = 0; !isPrivate && _hasCueHead && i < 2; i++)
            data = data[(data.Span.IndexOf((byte)'\n') + 1)..];
        // A short cue does not keep what it was unpacked from.
        return !isPrivate && _hasCueHead ? data.ToArray() : data;
    }

    /// <summary>Forgets the frames before, behind a place that was sought.</summary>
    internal void Reset() => _samples?.Reset();

    /// <summary>How long a frame lasts when its block does not say; 0 when that is not known.</summary>
    internal double DurationOf(ReadOnlySpan<byte> frame)
    {
        double unit = (double)Track.TimeBase.Numerator / Track.TimeBase.Denominator;
        if (_frameNanoseconds > 0)
            return _frameNanoseconds / 1e9 / unit;
        _samples ??= new PacketSamples(Track);
        return Track.SampleRate > 0 ? _samples.Of(frame) / (double)Track.SampleRate / unit : 0;
    }

    private MatroskaTrack With(List<(long, long, long, byte[])> encodings)
    {
        _encodings.AddRange(encodings);
        return this;
    }

    private long ToUnits(long nanoseconds) =>
        MediaTimeBase.Scale(nanoseconds, MediaTimeBase.PerSecond(NanosecondsPerSecond), Track.TimeBase);

    private static int ToInt(long value) => (int)Math.Clamp(value, 0, int.MaxValue);

    private static MediaColor? ReadColor(ReadOnlySpan<byte> described)
    {
        const int Untold = 2,
            Full = 2;
        (long primaries, long transfer, long matrix, long range) = (Untold, Untold, Untold, 0);
        var elements = new Ebml(described);
        while (elements.TryRead(out uint id, out ReadOnlySpan<byte> value))
        {
            if (id == MatroskaIds.ColorPrimaries)
                primaries = Ebml.ToNumber(value);
            else if (id == MatroskaIds.ColorTransfer)
                transfer = Ebml.ToNumber(value);
            else if (id == MatroskaIds.ColorMatrix)
                matrix = Ebml.ToNumber(value);
            else if (id == MatroskaIds.ColorRange)
                range = Ebml.ToNumber(value);
        }

        return MediaColor.Of(primaries, transfer, matrix, range == Full);
    }

    private static double ReadRoll(ReadOnlySpan<byte> projection)
    {
        double roll = 0;
        var elements = new Ebml(projection);
        while (elements.TryRead(out uint id, out ReadOnlySpan<byte> value))
        {
            if (id == MatroskaIds.ProjectionRoll)
                roll = Ebml.ToDouble(value);
        }

        return roll;
    }

    private static void ReadEncodings(ReadOnlySpan<byte> value, List<(long, long, long, byte[])> encodings, ref bool isEncrypted)
    {
        const int Most = 16;
        var all = new Ebml(value);
        while (all.TryRead(out uint id, out ReadOnlySpan<byte> encoding))
        {
            if (id != MatroskaIds.ContentEncoding || encodings.Count == Most)
                continue;
            long order = 0,
                scope = 1,
                type = 0,
                algorithm = 0;
            byte[] settings = [];
            var one = new Ebml(encoding);
            while (one.TryRead(out uint inner, out ReadOnlySpan<byte> part))
            {
                switch (inner)
                {
                    case MatroskaIds.ContentEncodingOrder:
                        order = Ebml.ToNumber(part);
                        break;
                    case MatroskaIds.ContentEncodingScope:
                        scope = Ebml.ToNumber(part);
                        break;
                    case MatroskaIds.ContentEncodingType:
                        type = Ebml.ToNumber(part);
                        break;
                    case MatroskaIds.ContentCompression:
                        var compression = new Ebml(part);
                        while (compression.TryRead(out uint kind, out ReadOnlySpan<byte> number))
                        {
                            if (kind == MatroskaIds.ContentAlgorithm)
                                algorithm = Ebml.ToNumber(number);
                            else if (kind == MatroskaIds.ContentSettings)
                                settings = number.ToArray();
                        }

                        break;
                }
            }

            if (type == 1)
                isEncrypted = true;
            else
                encodings.Add((order, scope, algorithm, settings));
        }
    }

    internal static LimitExceededException TooLong(MediaLimits limits) =>
        new($"A packet of the media file has more than {limits.MaxPacketBytes} bytes.");

    private static byte[] Inflate(ReadOnlyMemory<byte> data, MediaLimits limits, long most)
    {
        const int PartBytes = 1 << 14;
        using var input = new MemoryStream(data.ToArray());
        using var stream = new ZLibStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        byte[] part = new byte[PartBytes];
        try
        {
            for (int count; (count = stream.Read(part)) > 0; )
            {
                if (output.Length + count > most)
                    throw TooLong(limits);
                output.Write(part, 0, count);
            }
        }
        catch (Exception failure) when (failure is InvalidDataException or IOException)
        {
            throw new MalformedFileException("The media file is damaged: a compressed packet cannot be read.", failure);
        }

        return output.ToArray();
    }

    private static MediaTrack AddCodec(MediaTrack track, byte[] data, int bits)
    {
        string id = track.Codec;
        switch (id)
        {
            case "V_MPEG4/ISO/AVC":
                return track with { Codec = MediaCodecs.H264, CodecData = data };
            case "V_MPEGH/ISO/HEVC":
                return track with { Codec = MediaCodecs.Hevc, CodecData = data };
            case "V_AV1":
                return track with { Codec = MediaCodecs.Av1, CodecData = data };
            case "V_VP8":
                return track with { Codec = MediaCodecs.Vp8 };
            case "V_VP9":
                // WebM has a form of its own for the data, which says less than any key picture.
                return track with { Codec = MediaCodecs.Vp9 };
            case "V_MPEG4/ISO/SP" or "V_MPEG4/ISO/ASP" or "V_MPEG4/ISO/AP":
                return track with { Codec = MediaCodecs.Mpeg4, CodecData = data };
            case "V_MPEG1" or "V_MPEG2":
                return track with { Codec = MediaCodecs.Mpeg2 };
            case "V_MJPEG":
                return track with { Codec = MediaCodecs.MotionJpeg };
            case "V_MS/VFW/FOURCC":
                return AddWindowsVideo(track, data);
            case "A_MPEG/L1" or "A_MPEG/L2" or "A_MPEG/L3":
                return track with { Codec = MediaCodecs.Mp3 };
            case "A_OPUS":
                return track with { Codec = MediaCodecs.Opus, CodecData = data, SampleRate = OpusConfig.SampleRate };
            case "A_VORBIS":
                return track with { Codec = MediaCodecs.Vorbis, CodecData = data };
            case "A_FLAC":
                return track with { Codec = MediaCodecs.Flac, CodecData = data };
            case "A_ALAC":
                return track with { Codec = MediaCodecs.Alac, CodecData = data };
            case "A_AC3":
                return track with { Codec = MediaCodecs.Ac3 };
            case "A_EAC3":
                return track with { Codec = MediaCodecs.Eac3 };
            case "A_PCM/INT/LIT":
                return track with { Codec = MediaCodecs.PcmLittleEndian, BitsPerSample = bits };
            case "A_PCM/INT/BIG":
                return track with { Codec = MediaCodecs.PcmBigEndian, BitsPerSample = bits };
            case "A_PCM/FLOAT/IEEE":
                return track with { Codec = MediaCodecs.PcmFloat, BitsPerSample = bits };
            case "A_MS/ACM":
                return AddWindowsAudio(track, data);
            case "S_TEXT/UTF8" or "S_TEXT/ASCII":
                return track with { Codec = MediaCodecs.SubRip };
            case "S_TEXT/ASS" or "S_TEXT/SSA" or "S_ASS" or "S_SSA":
                return track with { Codec = MediaCodecs.Ass, CodecData = data };
            case "S_TEXT/WEBVTT" or "D_WEBVTT/SUBTITLES" or "D_WEBVTT/CAPTIONS":
                return track with { Codec = MediaCodecs.WebVtt, CodecData = data };
        }

        return id.StartsWith("A_AAC", StringComparison.Ordinal)
            ? AddAac(track, data)
            : track with
            {
                Codec = id.ToLowerInvariant(),
                CodecData = data,
            };
    }

    // Old files tell the kind of AAC in the name of the codec instead of in its data, such as A_AAC/MPEG4/LC/SBR.
    private static MediaTrack AddAac(MediaTrack track, byte[] data)
    {
        if (data.Length < 2)
        {
            string[] parts = track.Codec.Split('/');
            int kind = parts.Length > 2
                    ? parts[2] switch
                    {
                        "MAIN" => 1,
                        "SSR" => 3,
                        "LTP" => 4,
                        _ => 2,
                    }
                    : 2,
                rate = parts.Contains("SBR") ? track.SampleRate / 2 : track.SampleRate,
                index = Enumerable.Range(0, 13).FirstOrDefault(i => AacConfig.RateOf(i) == rate, -1);
            data = index < 0 ? [] : AacConfig.Write(kind, index, track.Channels == 8 ? 7 : track.Channels);
        }

        track = track with { Codec = MediaCodecs.Aac, CodecData = data };
        if (data.Length < 2)
            return track;
        AacConfig config = AacConfig.Read(data);
        return track with
        {
            SampleRate = config.SampleRate > 0 ? config.SampleRate : track.SampleRate,
            Channels = config.Channels > 0 ? config.Channels : track.Channels,
        };
    }

    // The head of a bitmap, as files of the format AVI have it.
    private static MediaTrack AddWindowsVideo(MediaTrack track, byte[] data)
    {
        const int HeadLength = 40;
        if (data.Length < HeadLength)
            return track with { Codec = "", CodecData = data };
        string name = Encoding.Latin1.GetString(data, 16, 4).ToUpperInvariant();
        return name switch
        {
            "XVID" or "DIVX" or "DX50" or "FMP4" or "MP4V" => track with
            {
                Codec = MediaCodecs.Mpeg4,
                CodecData = data.AsMemory(HeadLength),
            },
            // Their units stand behind start codes, not behind lengths.
            "H264" or "X264" => track with { Codec = "h264_annexb", CodecData = data.AsMemory(HeadLength) },
            "HEVC" or "X265" => track with { Codec = "hevc_annexb", CodecData = data.AsMemory(HeadLength) },
            "MJPG" => track with { Codec = MediaCodecs.MotionJpeg },
            _ => track with { Codec = name.Trim().ToLowerInvariant(), CodecData = data.AsMemory(HeadLength) },
        };
    }

    // The head of sound, as files of the format WAV have it.
    private static MediaTrack AddWindowsAudio(MediaTrack track, byte[] data)
    {
        const int HeadLength = 16,
            WithSize = 18;
        if (data.Length < HeadLength)
            return track with { Codec = "", CodecData = data };
        int kind = BinaryPrimitives.ReadUInt16LittleEndian(data),
            bits = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(14));
        ReadOnlyMemory<byte> own = data.Length > WithSize ? data.AsMemory(WithSize) : default;
        return kind switch
        {
            1 => track with { Codec = MediaCodecs.PcmLittleEndian, BitsPerSample = bits },
            3 => track with { Codec = MediaCodecs.PcmFloat, BitsPerSample = bits },
            0x50 or 0x55 => track with { Codec = MediaCodecs.Mp3 },
            0xFF => AddAac(track, own.ToArray()),
            0x2000 => track with { Codec = MediaCodecs.Ac3 },
            _ => track with { Codec = $"wav_{kind:x4}", CodecData = own },
        };
    }
}
