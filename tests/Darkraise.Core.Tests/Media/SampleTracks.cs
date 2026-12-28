using System.Buffers.Binary;
using System.Text;
using Darkraise.Media;

namespace Darkraise.Tests.Media;

/// <summary>A track that no encoder made: its packets have the headers that containers look at, and else numbers.</summary>
internal sealed record SampleTrack(MediaTrack Track, IReadOnlyList<MediaPacket> Packets);

/// <summary>Makes a track of every codec.</summary>
internal static class SampleTracks
{
    /// <summary>Every tenth picture is a key, and between them two of three are shown before the one that is decoded first.</summary>
    internal const int GroupLength = 10;

    internal const int PicturesPerSecond = 25;

    internal static readonly string[] Codecs =
    [
        MediaCodecs.H264,
        MediaCodecs.Hevc,
        MediaCodecs.Av1,
        MediaCodecs.Vp8,
        MediaCodecs.Vp9,
        MediaCodecs.Mpeg4,
        MediaCodecs.Mpeg2,
        MediaCodecs.MotionJpeg,
        MediaCodecs.Aac,
        MediaCodecs.Mp3,
        MediaCodecs.Opus,
        MediaCodecs.Vorbis,
        MediaCodecs.Flac,
        MediaCodecs.Alac,
        MediaCodecs.Ac3,
        MediaCodecs.Eac3,
        MediaCodecs.PcmLittleEndian,
        MediaCodecs.PcmBigEndian,
        MediaCodecs.PcmFloat,
        MediaCodecs.SubRip,
        MediaCodecs.WebVtt,
        MediaCodecs.Ass,
        MediaCodecs.TimedText,
    ];

    /// <summary>Makes a track that plays for some seconds.</summary>
    internal static SampleTrack Create(string codec, double seconds = 2)
    {
        switch (codec)
        {
            case MediaCodecs.H264:
                return Video(
                    codec,
                    "0164000AFFE100186764000AACD9447B011000000300100000030320F122596001000668EBE3CB22C0FDF8F800",
                    seconds,
                    isKey => Unit([isKey ? (byte)0x65 : (byte)0x41]),
                    reordered: 2
                );
            case MediaCodecs.Hevc:
                return Video(
                    codec,
                    "0101600000009000000000001EF000FCFDF8F800000F03200001001840010C01FFFF01600000030090000003000003001E959809"
                        + "210001002942010101600000030090000003000003001EA02083165959AE4CAF016808000003000800000300C84022000100064401C173D089",
                    seconds,
                    isKey => Unit([isKey ? (byte)0x26 : (byte)0x02, 1]),
                    reordered: 2
                );
            case MediaCodecs.Av1:
                return Video(
                    codec,
                    "81000C000A0A00000002AFF79B5F2008",
                    seconds,
                    isKey => isKey ? Convert.FromHexString("0A0A00000002AFF79B5F200830") : [0x30]
                );
            case MediaCodecs.Vp8:
                return Video(
                    codec,
                    "",
                    seconds,
                    isKey => isKey ? Convert.FromHexString("5025009D012A40003000") : [0x51, 0x25, 0]
                );
            case MediaCodecs.Vp9:
                return Video(
                    codec,
                    "000A820202020000",
                    seconds,
                    isKey => isKey ? Convert.FromHexString("824983420003F002F60438241C18") : [0x86, 0x00]
                );
            case MediaCodecs.Mpeg4:
                return Video(
                    codec,
                    "000001B001000001B58913000001000000012000C48D8800CD0204061443",
                    seconds,
                    isKey => [0, 0, 1, 0xB6, isKey ? (byte)0x10 : (byte)0x50]
                );
            case MediaCodecs.Mpeg2:
                return Video(
                    codec,
                    "",
                    seconds,
                    isKey =>
                        isKey
                            ? Convert.FromHexString("000001B304003013FFFFE018000001B5148200010000000001000008")
                            : [0, 0, 1, 0, 0, 0x10]
                );
            case MediaCodecs.MotionJpeg:
                return Video(codec, "", seconds, _ => [0xFF, 0xD8, 0xFF, 0xDB], isAllKeys: true);
            case MediaCodecs.Aac:
                return Audio(codec, [0x11, 0x90], seconds, 1024, 2, i => Fill([], 60 + i % 7, i));
            case MediaCodecs.Mp3:
                return Audio(codec, [], seconds, 1152, 2, i => Fill([0xFF, 0xFB, 0x94, 0], 384, i));
            case MediaCodecs.Opus:
                byte[] head = [.. "OpusHead"u8, 1, 2, 0, 0, 0x80, 0xBB, 0, 0, 0, 0, 0];
                BinaryPrimitives.WriteInt16LittleEndian(head.AsSpan(10), OpusPreSkip);
                return Audio(codec, head, seconds, 960, 2, i => Fill([0xFC], 40 + i % 5, i), -OpusPreSkip);
            case MediaCodecs.Vorbis:
                return Audio(codec, VorbisHeaders(), seconds, 1024, 2, i => Fill([0], 50 + i % 3, i), isFirstSilent: true);
            case MediaCodecs.Flac:
                byte[] info = Convert.FromHexString(
                    "664C61438000002210001000000000000000" + "0BB801F000000000" + "00000000000000000000000000000000"
                );
                return Audio(codec, info, seconds, 4096, 1, i => Fill([0xFF, 0xF8, 0xCA, 0x08, (byte)i], 90, i));
            case MediaCodecs.Alac:
                byte[] config = Convert.FromHexString("0000100000102 80A0E0200FF0000000000000000 0000BB80".Replace(" ", ""));
                return Audio(codec, config, seconds, 4096, 2, i => Fill([0x20], 80, i));
            case MediaCodecs.Ac3:
                return Audio(codec, [], seconds, 1536, 1, i => Fill(Convert.FromHexString("0B77480D0C402F"), 384, i));
            case MediaCodecs.Eac3:
                return Audio(codec, [], seconds, 1536, 2, i => Fill(Convert.FromHexString("0B77003F3480"), 128, i));
            case MediaCodecs.PcmLittleEndian:
            case MediaCodecs.PcmBigEndian:
                return Audio(codec, [], seconds, 1024, 2, i => Fill([], 4096, i), bits: 16);
            case MediaCodecs.PcmFloat:
                return Audio(codec, [], seconds, 1024, 2, i => Fill([], 8192, i), bits: 32);
            case MediaCodecs.SubRip:
                return Text(codec, "", seconds, i => Encoding.UTF8.GetBytes($"Line <i>{i}</i>"));
            case MediaCodecs.WebVtt:
                return Text(codec, "WEBVTT", seconds, i => Encoding.UTF8.GetBytes($"Cue {i} \u00E9"));
            case MediaCodecs.Ass:
                return Text(
                    codec,
                    "[Script Info]\nScriptType: v4.00+\n\n[Events]\nFormat: Layer, Start, End, Style, Text\n",
                    seconds,
                    i => Encoding.UTF8.GetBytes($"{i},0,Default,,0,0,0,,Line {i}")
                );
            case MediaCodecs.TimedText:
                return Text(codec, "", seconds, i => [0, 5, .. Encoding.UTF8.GetBytes($"Text{i % 10}")]);
            default:
                throw new ArgumentOutOfRangeException(nameof(codec), codec, null);
        }
    }

    /// <summary>Writes tracks into a file, their packets in the order of their times.</summary>
    internal static byte[] Write(MediaFormat format, MediaWriteOptions? options, params SampleTrack[] tracks)
    {
        using var stream = new MemoryStream();
        using MediaWriter writer = MediaWriter.Create(stream, format, options);
        foreach (SampleTrack track in tracks)
            writer.AddTrack(track.Track);
        foreach (
            MediaPacket packet in tracks
                .SelectMany((track, i) => track.Packets.Select(packet => packet with { Track = i }))
                .OrderBy(packet => tracks[packet.Track].Track.TimeBase.ToTimeSpan(packet.DecodeTime))
        )
            writer.Write(packet);
        writer.Finish();
        return stream.ToArray();
    }

    /// <summary>Writes a track of AAC as a file of nothing else.</summary>
    internal static byte[] WriteAdts(SampleTrack track) =>
        [
            .. track.Packets.SelectMany(packet =>
            {
                int length = 7 + packet.Data.Length;
                // Low complexity, 48,000 samples a second, two channels.
                byte[] head =
                [
                    0xFF,
                    0xF1,
                    0x4C,
                    (byte)(0x80 | length >> 11),
                    (byte)(length >> 3),
                    (byte)(length << 5 | 0x1F),
                    0xFC,
                ];
                return (byte[])[.. head, .. packet.Data.Span];
            }),
        ];

    private const int OpusPreSkip = 312;

    private static SampleTrack Video(
        string codec,
        string data,
        double seconds,
        Func<bool, byte[]> start,
        int reordered = 0,
        bool isAllKeys = false
    )
    {
        const int PerPicture = 40;
        var packets = new List<MediaPacket>();
        for (int i = 0; i < (int)Math.Ceiling(seconds * PicturesPerSecond / GroupLength) * GroupLength; i++)
        {
            int place = i % GroupLength,
                shown = reordered == 0 || place == 0 ? i
                : place % 3 == 1 ? i + 2
                : i - 1;
            bool isKey = isAllKeys || place == 0;
            byte[] picture = start(isKey);
            picture = Fill(picture, (isKey ? 300 : 80) + i, i);
            if (codec is MediaCodecs.H264 or MediaCodecs.Hevc)
                BinaryPrimitives.WriteInt32BigEndian(picture, picture.Length - 4);
            packets.Add(new MediaPacket(0, shown * PerPicture, (i - reordered) * PerPicture, PerPicture, isKey, picture));
        }

        return new SampleTrack(
            new MediaTrack
            {
                Kind = MediaKind.Video,
                Codec = codec,
                CodecData = Convert.FromHexString(data),
                TimeBase = MediaTimeBase.PerSecond(1000),
                Width = 64,
                Height = 48,
            },
            packets
        );
    }

    private static SampleTrack Audio(
        string codec,
        byte[] data,
        double seconds,
        int samples,
        int channels,
        Func<int, byte[]> packet,
        long start = 0,
        int bits = 0,
        bool isFirstSilent = false
    )
    {
        const int Rate = 48000;
        var packets = new List<MediaPacket>();
        long time = start;
        for (int i = 0; time < seconds * Rate; i++)
        {
            int duration = isFirstSilent && i == 0 ? 0 : samples;
            packets.Add(new MediaPacket(0, time, time, duration, true, packet(i)));
            time += duration;
        }

        return new SampleTrack(
            new MediaTrack
            {
                Kind = MediaKind.Audio,
                Codec = codec,
                CodecData = data,
                TimeBase = MediaTimeBase.PerSecond(Rate),
                SampleRate = Rate,
                Channels = channels,
                BitsPerSample = bits,
            },
            packets
        );
    }

    private static SampleTrack Text(string codec, string data, double seconds, Func<int, byte[]> cue)
    {
        var packets = new List<MediaPacket>();
        for (int i = 0; i * 400 < seconds * 1000; i++)
            packets.Add(new MediaPacket(0, i * 400, i * 400, 300, true, cue(i)));
        return new SampleTrack(
            new MediaTrack
            {
                Kind = MediaKind.Text,
                Codec = codec,
                CodecData = Encoding.UTF8.GetBytes(data),
                TimeBase = MediaTimeBase.PerSecond(1000),
            },
            packets
        );
    }

    // Room for the length, and the head of the unit.
    private static byte[] Unit(byte[] head) => [0, 0, 0, 0, .. head];

    // No byte is so small that it looks like the start of a unit, nor one of the marks of MPEG sound.
    private static byte[] Fill(byte[] start, int length, int seed)
    {
        byte[] data = new byte[Math.Max(length, start.Length)];
        start.CopyTo(data, 0);
        for (int i = start.Length; i < data.Length; i++)
            data[i] = (byte)(4 + (i * 31 + seed * 17) % 200);
        return data;
    }

    // Of the third header only its end is true: one mode, with long blocks.
    private static byte[] VorbisHeaders()
    {
        byte[] first = [1, .. "vorbis"u8, 0, 0, 0, 0, 2, 0x80, 0xBB, 0, 0, .. new byte[12], 0xB8, 1],
            second = [3, .. "vorbis"u8, 1, 0, 0, 0, (byte)'x', 0, 0, 0, 0, 1],
            third = [5, .. "vorbis"u8, 0xFF, 0xFF, 0x40, 0, 0, 0, 0, 0x80];
        return [2, (byte)first.Length, (byte)second.Length, .. first, .. second, .. third];
    }
}
