using System.Buffers.Binary;
using System.Text;
using Darkraise.IO.Containers;
using Darkraise.Media.Codecs;

namespace Darkraise.Media.Mp4;

/// <summary>What an entry of the <c>stsd</c> box tells about the samples of a track.</summary>
internal static class Mp4SampleEntry
{
    private const int VideoLength = 78;
    private const int AudioLength = 28;

    /// <summary>Adds what an entry tells to a track.</summary>
    internal static MediaTrack Describe(MediaSource source, IsoBox entry, MediaTrack track)
    {
        byte[] data = source.ReadKept(entry.PayloadOffset, Math.Min(entry.PayloadSize, 4096), "a track's description");
        track = track with { Codec = NameOf(entry.TypeName) };
        int before = track.Kind switch
        {
            MediaKind.Video => VideoLength,
            MediaKind.Audio => AudioLength,
            _ => 8,
        };
        if (data.Length < before)
            return track;
        if (track.Kind == MediaKind.Video)
        {
            track = track with
            {
                Width = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(24)),
                Height = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(26)),
            };
        }
        else if (track.Kind == MediaKind.Audio)
        {
            (track, before) = DescribeSound(entry.TypeName, data, track);
        }

        if (entry.TypeName is "tx3g")
            return track with { CodecData = data.AsMemory(8) };
        // What ends an entry of QuickTime need not be a box.
        List<IsoBox> boxes = FindBoxes(source, entry.PayloadOffset + before, entry.Offset + entry.Size);
        foreach (IsoBox wave in boxes.Where(box => box.TypeName == "wave").ToArray())
            boxes.AddRange(FindBoxes(source, wave.PayloadOffset, wave.Offset + wave.Size));
        if (entry.TypeName is "encv" or "enca" or "enct")
        {
            string? plain = FindPlainName(source, boxes);
            track = track with { IsEncrypted = true, Codec = plain is null ? track.Codec : NameOf(plain) };
        }

        foreach (IsoBox box in boxes)
            track = Add(source, track, box);
        return track;
    }

    private static MediaTrack Add(MediaSource source, MediaTrack track, IsoBox box)
    {
        switch (box.TypeName)
        {
            case "avcC" when track.Codec == MediaCodecs.H264:
            case "hvcC" when track.Codec == MediaCodecs.Hevc:
            case "av1C" when track.Codec == MediaCodecs.Av1:
            case "vttC" when track.Codec == MediaCodecs.WebVtt:
                return track with { CodecData = Read() };
            case "vpcC" when track.Codec is MediaCodecs.Vp9 && box.PayloadSize >= 4:
                byte[] vpx = Read();
                // Before version 1 the record had other fields.
                return track with
                {
                    CodecData = vpx.AsMemory(4),
                    Color = track.Color ?? (vpx[0] == 1 ? VpxConfig.ColorOf(vpx.AsSpan(4)) : null),
                };
            case "colr" when box.PayloadSize >= 10:
                return track with { Color = ReadColor(Read()) ?? track.Color };
            case "esds":
                return DescribeStream(Read(), track);
            case "dOps":
                return OpusConfig.FromBox(Read()) is { } head
                    ? track with
                    {
                        CodecData = head,
                        Channels = OpusConfig.ChannelsOf(head),
                        SampleRate = OpusConfig.SampleRate,
                    }
                    : track;
            case "dfLa":
                byte[] data = FlacConfig.Create(Read().AsSpan(4..));
                (int rate, int channels, _) = FlacConfig.Describe(data);
                return rate == 0 ? track : track with { CodecData = data, SampleRate = rate, Channels = channels };
            case "alac" when track.Codec == MediaCodecs.Alac && box.PayloadSize >= 28:
                byte[] cookie = Read()[4..];
                return track with
                {
                    CodecData = cookie,
                    Channels = cookie[9],
                    SampleRate = (int)Math.Min(BinaryPrimitives.ReadUInt32BigEndian(cookie.AsSpan(20)), int.MaxValue),
                };
            case "pcmC" when box.PayloadSize >= 6 && track.Codec is MediaCodecs.PcmBigEndian or MediaCodecs.PcmFloat:
                byte[] format = Read();
                bool isLittle = (format[4] & 1) != 0;
                return track with
                {
                    BitsPerSample = format[5],
                    Codec =
                        track.Codec == MediaCodecs.PcmFloat
                            ? isLittle
                                ? MediaCodecs.PcmFloat
                                : "pcm_float_be"
                            : isLittle
                                ? MediaCodecs.PcmLittleEndian
                                : MediaCodecs.PcmBigEndian,
                };
            case "enda" when track.Codec is MediaCodecs.PcmBigEndian or "pcm_float_be" && box.PayloadSize >= 2:
                if (source.ReadKept(box.PayloadOffset, 2, "the order of bytes")[1] != 1)
                    return track;
                return track with
                {
                    Codec = track.Codec == MediaCodecs.PcmBigEndian ? MediaCodecs.PcmLittleEndian : MediaCodecs.PcmFloat,
                };
            default:
                return track;
        }

        byte[] Read()
        {
            byte[] content = source.ReadKept(box.PayloadOffset, box.PayloadSize, $"the box '{box.TypeName}'");
            return content.Length >= 4 ? content : new byte[4];
        }
    }

    // The kind "nclc" of QuickTime says nothing of the range; others hold a profile.
    private static MediaColor? ReadColor(ReadOnlySpan<byte> box)
    {
        const int WithRange = 11;
        if (!box.StartsWith("nclx"u8) && !box.StartsWith("nclc"u8))
            return null;
        return MediaColor.Of(
            BinaryPrimitives.ReadUInt16BigEndian(box[4..]),
            BinaryPrimitives.ReadUInt16BigEndian(box[6..]),
            BinaryPrimitives.ReadUInt16BigEndian(box[8..]),
            box[3] == 'x' && box.Length >= WithRange && box[10] >> 7 != 0
        );
    }

    private static (MediaTrack Track, int Before) DescribeSound(string type, byte[] data, MediaTrack track)
    {
        const int OldLength = 16,
            LongLength = 36;
        int version = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(8)),
            channels = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(16)),
            bits = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(18));
        double rate = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(24)) / 65536.0;
        int before = AudioLength;
        if (version == 1 && data.Length >= AudioLength + OldLength)
        {
            before += OldLength;
        }
        else if (version == 2 && data.Length >= AudioLength + LongLength)
        {
            const uint Float = 1,
                BigEndian = 2;
            before += LongLength;
            rate = BinaryPrimitives.ReadDoubleBigEndian(data.AsSpan(32));
            channels = (int)Math.Min(BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(40)), ushort.MaxValue);
            bits = (int)Math.Min(BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(48)), 64);
            uint flags = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(52));
            if (type == "lpcm")
                track = track with
                {
                    Codec =
                        (flags & Float) != 0
                            ? (flags & BigEndian) != 0
                                ? "pcm_float_be"
                                : MediaCodecs.PcmFloat
                            : (flags & BigEndian) != 0
                                ? MediaCodecs.PcmBigEndian
                                : MediaCodecs.PcmLittleEndian,
                };
        }

        bits = type switch
        {
            "in24" => 24,
            "in32" or "fl32" => 32,
            "fl64" => 64,
            _ => bits,
        };
        bool isPlain = track.Codec.StartsWith("pcm", StringComparison.Ordinal);
        if (type == "raw " && bits != 8)
            track = track with { Codec = MediaCodecs.PcmBigEndian };
        return (
            track with
            {
                Channels = channels,
                SampleRate = rate is > 0 and < int.MaxValue ? (int)rate : 0,
                BitsPerSample = isPlain ? bits : 0,
            },
            before
        );
    }

    // The descriptors of MPEG-4 (ISO/IEC 14496-1, 7.2.6), one in the other.
    private static MediaTrack DescribeStream(byte[] box, MediaTrack track)
    {
        const int Stream = 3,
            Decoder = 4,
            Own = 5;
        var reader = new MediaBytes(box.AsSpan(4..), "the description of a stream");
        while (reader.Remaining >= 2)
        {
            int kind = reader.U8(),
                length = 0;
            for (int i = 0; i < 4; i++)
            {
                byte part = reader.U8();
                length = length << 7 | part & 0x7F;
                if (part < 0x80)
                    break;
            }

            if (kind == Stream)
            {
                reader.Skip(2);
                int flags = reader.U8();
                if ((flags & 0x80) != 0)
                    reader.Skip(2);
                if ((flags & 0x40) != 0)
                    reader.Skip(reader.U8());
                if ((flags & 0x20) != 0)
                    reader.Skip(2);
            }
            else if (kind == Decoder)
            {
                track = track with { Codec = NameOf(reader.U8()) ?? track.Codec };
                reader.Skip(12);
            }
            else if (kind == Own)
            {
                byte[] data = reader.Take(Math.Min(length, reader.Remaining)).ToArray();
                if (track.Codec != MediaCodecs.Aac)
                    return track with { CodecData = data };
                AacConfig config = AacConfig.Read(data);
                return track with
                {
                    CodecData = data,
                    SampleRate = config.SampleRate > 0 ? config.SampleRate : track.SampleRate,
                    Channels = config.Channels > 0 ? config.Channels : track.Channels,
                };
            }
            else
            {
                break;
            }
        }

        return track;
    }

    private static string? NameOf(byte objectType) =>
        objectType switch
        {
            0x20 => MediaCodecs.Mpeg4,
            0x21 => MediaCodecs.H264,
            0x23 => MediaCodecs.Hevc,
            0x40 or 0x66 or 0x67 or 0x68 => MediaCodecs.Aac,
            >= 0x60 and <= 0x65 or 0x6A => MediaCodecs.Mpeg2,
            0x69 or 0x6B => MediaCodecs.Mp3,
            0x6C => MediaCodecs.MotionJpeg,
            0xA5 => MediaCodecs.Ac3,
            0xA6 => MediaCodecs.Eac3,
            0xAD => MediaCodecs.Opus,
            0xDD => MediaCodecs.Vorbis,
            _ => null,
        };

    private static string NameOf(string type) =>
        type switch
        {
            "avc1" or "avc2" or "avc3" or "avc4" => MediaCodecs.H264,
            "hvc1" or "hev1" or "dvh1" or "dvhe" => MediaCodecs.Hevc,
            "av01" => MediaCodecs.Av1,
            "vp08" => MediaCodecs.Vp8,
            "vp09" => MediaCodecs.Vp9,
            "mp4v" => MediaCodecs.Mpeg4,
            "jpeg" or "mjpa" or "mjpg" => MediaCodecs.MotionJpeg,
            "mp4a" => MediaCodecs.Aac,
            ".mp3" or "mp3 " or "ms\0U" => MediaCodecs.Mp3,
            "Opus" => MediaCodecs.Opus,
            "fLaC" => MediaCodecs.Flac,
            "alac" => MediaCodecs.Alac,
            "ac-3" => MediaCodecs.Ac3,
            "ec-3" => MediaCodecs.Eac3,
            "raw " or "sowt" => MediaCodecs.PcmLittleEndian,
            "twos" or "in24" or "in32" or "ipcm" or "lpcm" => MediaCodecs.PcmBigEndian,
            "fpcm" => MediaCodecs.PcmFloat,
            "fl32" or "fl64" => "pcm_float_be",
            "tx3g" => MediaCodecs.TimedText,
            "wvtt" => MediaCodecs.WebVtt,
            _ => type.Trim().ToLowerInvariant(),
        };

    private static string? FindPlainName(MediaSource source, List<IsoBox> boxes)
    {
        foreach (IsoBox box in boxes.Where(box => box.TypeName == "sinf"))
        {
            foreach (IsoBox inner in FindBoxes(source, box.PayloadOffset, box.Offset + box.Size))
            {
                if (inner.TypeName == "frma" && inner.PayloadSize >= 4)
                    return Encoding.Latin1.GetString(source.ReadKept(inner.PayloadOffset, 4, "the name of a codec"));
            }
        }

        return null;
    }

    // Boxes up to the first that is none.
    private static List<IsoBox> FindBoxes(MediaSource source, long start, long end)
    {
        const int Header = 8,
            Most = 64;
        var boxes = new List<IsoBox>();
        Span<byte> header = stackalloc byte[Header];
        while (end - start >= Header && boxes.Count < Most && source.Bytes.ReadAt(start, header) == Header)
        {
            long size = BinaryPrimitives.ReadUInt32BigEndian(header);
            if (size < Header || size > end - start)
                break;
            boxes.Add(new IsoBox(BinaryPrimitives.ReadUInt32BigEndian(header[4..]), start, Header, size, null));
            start += size;
        }

        return boxes;
    }
}
