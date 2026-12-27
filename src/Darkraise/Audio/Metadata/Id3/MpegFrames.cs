using System.Buffers.Binary;

namespace Darkraise.Audio.Metadata.Id3;

/// <summary>The frames of MPEG audio, as far as they tell how long a file plays.</summary>
internal static class MpegFrames
{
    // How far behind the tag the sound may begin, and how many frames of one bit rate make a file of one.
    private const int MaxSearch = 1 << 17;
    private const int MinFrames = 64;

    private static readonly short[][] s_rates =
    [
        [32, 64, 96, 128, 160, 192, 224, 256, 288, 320, 352, 384, 416, 448],
        [32, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 384],
        [32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320],
        [32, 48, 56, 64, 80, 96, 112, 128, 144, 160, 176, 192, 224, 256],
        [8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160],
    ];

    /// <summary>Measures the sound between two places; null when there is none.</summary>
    internal static TimeSpan? Measure(TagSource source, long start, long end)
    {
        if (Find(source, start, end) is not { } found)
            return null;
        (long offset, Header first) = found;
        if (CountedFrames(source, offset, end, first) is { } counted)
            return TimeSpan.FromSeconds((double)counted * first.Samples / first.SampleRate);

        // One bit rate makes the length of the file say how long it plays. If it changes, the frames are counted.
        long frames = 0;
        bool isSteady = true;
        Span<byte> buffer = stackalloc byte[4];
        for (long at = offset; at < end; )
        {
            if (Header.Read(source.Peek(at, buffer)) is not { } header)
                break;
            isSteady &= header.BitRate == first.BitRate;
            at += header.Length;
            if (++frames == MinFrames && isSteady)
                return TimeSpan.FromSeconds((end - offset) * 8.0 / first.BitRate);
        }

        return TimeSpan.FromSeconds((double)frames * first.Samples / first.SampleRate);
    }

    // The first header that another one follows where it should; a lone one at the end of a file counts too.
    private static (long Offset, Header Header)? Find(TagSource source, long start, long end)
    {
        var bytes = new byte[(int)Math.Clamp(end - start, 0, MaxSearch)];
        ReadOnlySpan<byte> left = source.Peek(start, bytes);
        Span<byte> buffer = stackalloc byte[4];
        for (int at = 0; at + 4 <= left.Length; at++)
        {
            int next = left[at..].IndexOf((byte)0xFF);
            if (next < 0)
                break;
            at += next;
            if (Header.Read(left[at..]) is not { } header)
                continue;
            long after = start + at + header.Length;
            // What is behind the end belongs to a tag.
            if (after == end || (after < end && Header.Read(source.Peek(after, buffer)) is { } second && second.IsLike(header)))
                return (start + at, header);
        }

        return null;
    }

    // The first frame of many files is silent and says how many follow it.
    private static long? CountedFrames(TagSource source, long offset, long end, Header header)
    {
        Span<byte> buffer = stackalloc byte[64];
        ReadOnlySpan<byte> frame = source.Peek(offset, buffer[..(int)Math.Min(end - offset, buffer.Length)]);
        int side = 4 + (header.IsFirstVersion ? (header.IsMono ? 17 : 32) : (header.IsMono ? 9 : 17));
        if (frame.Length >= side + 12 && (frame[side..].StartsWith("Xing"u8) || frame[side..].StartsWith("Info"u8)))
            return (frame[side + 7] & 1) != 0 && BinaryPrimitives.ReadUInt32BigEndian(frame[(side + 8)..]) is > 0 and var count
                ? count
                : null;
        return
            frame.Length >= 54
            && frame[36..].StartsWith("VBRI"u8)
            && BinaryPrimitives.ReadUInt32BigEndian(frame[50..]) is > 0 and var all
            ? all
            : null;
    }

    private readonly record struct Header(int Version, int Layer, int BitRate, int SampleRate, int Length, bool IsMono)
    {
        internal bool IsFirstVersion => Version == 3;

        internal int Samples =>
            Layer == 1 ? 384
            : Layer == 3 && !IsFirstVersion ? 576
            : 1152;

        internal bool IsLike(Header other) => (Version, Layer, SampleRate) == (other.Version, other.Layer, other.SampleRate);

        internal static Header? Read(ReadOnlySpan<byte> bytes)
        {
            if (bytes.Length < 4 || bytes[0] != 0xFF || (bytes[1] & 0xE0) != 0xE0)
                return null;
            int version = (bytes[1] >> 3) & 3,
                layer = 4 - ((bytes[1] >> 1) & 3),
                rate = bytes[2] >> 4,
                frequency = (bytes[2] >> 2) & 3;
            if (version == 1 || layer == 4 || rate is 0 or 15 || frequency == 3)
                return null;
            int bitRate =
                s_rates[
                    version == 3 ? layer - 1
                    : layer == 1 ? 3
                    : 4
                ][rate - 1] * 1000;
            int sampleRate =
                (
                    frequency switch
                    {
                        0 => 44100,
                        1 => 48000,
                        _ => 32000,
                    }
                )
                >> (
                    version == 3 ? 0
                    : version == 2 ? 1
                    : 2
                );
            int padding = (bytes[2] >> 1) & 1;
            int length =
                layer == 1
                    ? ((12 * bitRate / sampleRate) + padding) * 4
                    : (layer == 3 && version != 3 ? 72 : 144) * bitRate / sampleRate + padding;
            return new(version, layer, bitRate, sampleRate, length, bytes[3] >> 6 == 3);
        }
    }
}
