using System.Buffers.Binary;
using Darkraise.Audio.Mpeg;

namespace Darkraise.Audio.Metadata.Id3;

/// <summary>The frames of MPEG audio, as far as they tell how long a file plays.</summary>
internal static class MpegFrames
{
    // How far behind the tag the sound may begin, and how many frames of one bit rate make a file of one.
    private const int MaxSearch = 1 << 18;
    private const int MinFrames = 64;

    /// <summary>Measures the sound between two places; null when there is none.</summary>
    internal static TimeSpan? Measure(TagSource source, long start, long end)
    {
        if (Find(source, start, end) is not { } found)
            return null;
        (long offset, MpegHeader first) = found;
        if (CountedFrames(source, offset, end, first) is { } counted)
            return TimeSpan.FromSeconds((double)counted * first.Samples / first.SampleRate);

        // One bit rate makes the length of the file say how long it plays. If it changes, the frames are counted.
        long frames = 0;
        bool isSteady = true;
        Span<byte> buffer = stackalloc byte[4];
        for (long at = offset; at < end; )
        {
            if (MpegHeader.Read(source.Peek(at, buffer)) is not { BitRate: > 0 } header)
                break;
            isSteady &= header.BitRate == first.BitRate;
            at += header.Length;
            if (++frames == MinFrames && isSteady)
                return TimeSpan.FromSeconds((end - offset) * 8.0 / first.BitRate);
        }

        return TimeSpan.FromSeconds((double)frames * first.Samples / first.SampleRate);
    }

    // The first header that another one follows where it should; a lone one at the end of a file counts too.
    private static (long Offset, MpegHeader Header)? Find(TagSource source, long start, long end)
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
            if (MpegHeader.Read(left[at..]) is not { BitRate: > 0 } header)
                continue;
            long after = start + at + header.Length;
            // What is behind the end belongs to a tag.
            if (
                after == end
                || (after < end && MpegHeader.Read(source.Peek(after, buffer)) is { } second && second.IsLike(header))
            )
                return (start + at, header);
        }

        return null;
    }

    // The first frame of many files is silent and says how many follow it.
    private static long? CountedFrames(TagSource source, long offset, long end, MpegHeader header)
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
}
