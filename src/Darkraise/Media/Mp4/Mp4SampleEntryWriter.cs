using System.Buffers.Binary;
using Darkraise.Media.Codecs;

namespace Darkraise.Media.Mp4;

/// <summary>Writes what the <c>stsd</c> box tells about a track.</summary>
internal static class Mp4SampleEntryWriter
{
    internal static void Write(Mp4BoxWriter box, MediaTrack track, ReadOnlyMemory<byte> data)
    {
        (string type, string inner, int objectType) = track.Codec switch
        {
            MediaCodecs.H264 => ("avc1", "avcC", 0),
            MediaCodecs.Hevc => ("hvc1", "hvcC", 0),
            MediaCodecs.Av1 => ("av01", "av1C", 0),
            MediaCodecs.Vp8 => ("vp08", "vpcC", 0),
            MediaCodecs.Vp9 => ("vp09", "vpcC", 0),
            MediaCodecs.Mpeg4 => ("mp4v", "esds", 0x20),
            MediaCodecs.Mpeg2 => ("mp4v", "esds", 0x61),
            MediaCodecs.MotionJpeg => ("mp4v", "esds", 0x6C),
            MediaCodecs.Aac => ("mp4a", "esds", 0x40),
            MediaCodecs.Mp3 => ("mp4a", "esds", track.SampleRate < 32000 ? 0x69 : 0x6B),
            MediaCodecs.Vorbis => ("mp4a", "esds", 0xDD),
            MediaCodecs.Opus => ("Opus", "dOps", 0),
            MediaCodecs.Flac => ("fLaC", "dfLa", 0),
            MediaCodecs.Alac => ("alac", "alac", 0),
            MediaCodecs.Ac3 => ("ac-3", "dac3", 0),
            MediaCodecs.Eac3 => ("ec-3", "dec3", 0),
            MediaCodecs.PcmFloat => ("fpcm", "pcmC", 0),
            MediaCodecs.PcmLittleEndian or MediaCodecs.PcmBigEndian => ("ipcm", "pcmC", 0),
            MediaCodecs.TimedText => ("tx3g", "", 0),
            MediaCodecs.WebVtt => ("wvtt", "vttC", 0),
            _ => throw new InvalidOperationException(track.Codec),
        };
        box.Box(
            type,
            () =>
            {
                box.Zeros(6);
                box.U16(1);
                if (track.Kind == MediaKind.Video)
                    WritePicture(box, track);
                else if (track.Kind == MediaKind.Audio)
                    WriteSound(box, track);
                if (track.Color is { } color)
                    WriteColor(box, color);
                if (inner == "esds")
                    box.FullBox("esds", 0, 0, () => box.Bytes(DescribeStream(track, (byte)objectType, data.Span)));
                else if (data.IsEmpty && track.Kind == MediaKind.Video)
                    return;
                else if (inner is "vpcC" or "dfLa" or "alac" or "pcmC")
                    box.FullBox(inner, inner == "vpcC" ? 1 : 0, 0, () => box.Bytes(ContentOf(track, data.Span)));
                else if (inner.Length > 0)
                    box.Box(inner, () => box.Bytes(ContentOf(track, data.Span)));
                else
                    box.Bytes(ContentOf(track, data.Span));
            }
        );
    }

    private static byte[] ContentOf(MediaTrack track, ReadOnlySpan<byte> data) =>
        track.Codec switch
        {
            MediaCodecs.Opus => OpusConfig.ToBox(data),
            MediaCodecs.Vp9 => VpxConfig.WithColor(data, track.Color),
            MediaCodecs.Flac => data[4..].ToArray(),
            MediaCodecs.PcmFloat or MediaCodecs.PcmLittleEndian => [1, (byte)track.BitsPerSample],
            MediaCodecs.PcmBigEndian => [0, (byte)track.BitsPerSample],
            MediaCodecs.Ac3 or MediaCodecs.Eac3 when data.IsEmpty => Ac3Box.Guess(track).ToBytes(track.Codec == MediaCodecs.Eac3),
            MediaCodecs.WebVtt when data.IsEmpty => "WEBVTT"u8.ToArray(),
            // White on nothing, at the bottom, in a letter of 18 points.
            MediaCodecs.TimedText when data.IsEmpty =>
            [
                0,
                0,
                0,
                0,
                1,
                0xFF,
                0,
                0,
                0,
                0,
                0,
                0,
                0,
                0,
                0,
                0,
                0,
                0,
                0,
                0,
                0,
                0,
                0,
                1,
                0,
                18,
                0xFF,
                0xFF,
                0xFF,
                0xFF,
                0,
                0,
                0,
                18,
                (byte)'f',
                (byte)'t',
                (byte)'a',
                (byte)'b',
                0,
                1,
                0,
                1,
                5,
                (byte)'S',
                (byte)'e',
                (byte)'r',
                (byte)'i',
                (byte)'f',
            ],
            _ => data.ToArray(),
        };

    private static void WritePicture(Mp4BoxWriter box, MediaTrack track)
    {
        const int NameBytes = 32,
            Depth = 24;
        const uint Resolution = 72 << 16;
        box.Zeros(16);
        box.U16(Math.Min(track.Width, ushort.MaxValue));
        box.U16(Math.Min(track.Height, ushort.MaxValue));
        box.U32(Resolution);
        box.U32(Resolution);
        box.U32(0);
        box.U16(1);
        box.Zeros(NameBytes);
        box.U16(Depth);
        box.U16(ushort.MaxValue);
    }

    private static void WriteColor(Mp4BoxWriter box, MediaColor color) =>
        box.Box(
            "colr",
            () =>
            {
                box.Bytes("nclx"u8);
                box.U16(color.Primaries);
                box.U16(color.Transfer);
                box.U16(color.Matrix);
                box.U8(color.IsFullRange ? 0x80 : 0);
            }
        );

    private static void WriteSound(Mp4BoxWriter box, MediaTrack track)
    {
        const int UsualBits = 16;
        box.Zeros(8);
        box.U16(Math.Min(track.Channels, ushort.MaxValue));
        box.U16(track.BitsPerSample > 0 ? track.BitsPerSample : UsualBits);
        box.U32(0);
        // There is only room for 16 bits; what is more stands in the data of the codec.
        box.U32(track.SampleRate <= ushort.MaxValue ? (long)track.SampleRate << 16 : 0);
    }

    // The descriptors of MPEG-4 (ISO/IEC 14496-1, 7.2.6).
    private static byte[] DescribeStream(MediaTrack track, byte objectType, ReadOnlySpan<byte> data)
    {
        const byte Stream = 3,
            Decoder = 4,
            Own = 5,
            Sync = 6,
            Video = 0x11,
            Audio = 0x15;
        byte[] own = data.IsEmpty ? [] : [Own, .. LengthOf(data.Length), .. data],
            decoder = [objectType, track.Kind == MediaKind.Video ? Video : Audio, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, .. own],
            id = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(id, (ushort)track.Id);
        byte[] stream = [.. id, 0, Decoder, .. LengthOf(decoder.Length), .. decoder, Sync, .. LengthOf(1), 2];
        return [Stream, .. LengthOf(stream.Length), .. stream];
    }

    private static byte[] LengthOf(int length) =>
        [
            (byte)(0x80 | length >> 21 & 0x7F),
            (byte)(0x80 | length >> 14 & 0x7F),
            (byte)(0x80 | length >> 7 & 0x7F),
            (byte)(length & 0x7F),
        ];
}
