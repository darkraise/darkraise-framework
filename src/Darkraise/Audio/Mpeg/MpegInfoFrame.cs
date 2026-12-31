using System.Buffers.Binary;

namespace Darkraise.Audio.Mpeg;

/// <summary>What encoders say of a file in a first frame that has no sound.</summary>
/// <param name="Frames">How many frames follow; 0 when it is not told.</param>
/// <param name="Bytes">How many bytes they have with this one; 0 when it is not told.</param>
/// <param name="Before">How many samples the encoder put before the sound; null when it is not told.</param>
/// <param name="After">How many behind it.</param>
internal readonly record struct MpegInfoFrame(uint Frames, uint Bytes, int? Before, int After)
{
    /// <summary>Reads it; null when the frame is one of sound.</summary>
    internal static MpegInfoFrame? Read(in MpegHeader header, ReadOnlySpan<byte> frame)
    {
        const int VbriAt = 36,
            VbriLength = 18;
        if (frame.Length >= VbriAt + VbriLength && frame[VbriAt..].StartsWith("VBRI"u8))
            return new MpegInfoFrame(
                BinaryPrimitives.ReadUInt32BigEndian(frame[(VbriAt + 14)..]),
                BinaryPrimitives.ReadUInt32BigEndian(frame[(VbriAt + 10)..]),
                null,
                0
            );
        int at = MpegHeader.Size + SideLength(header);
        if (frame.Length < at + 8 || !(frame[at..].StartsWith("Xing"u8) || frame[at..].StartsWith("Info"u8)))
            return null;
        uint flags = BinaryPrimitives.ReadUInt32BigEndian(frame[(at + 4)..]);
        at += 8;
        uint frames = Take(frame, 1, 4),
            bytes = Take(frame, 2, 4);
        Take(frame, 4, 100);
        Take(frame, 8, 4);

        // The name of the encoder follows, and behind it what else it tells.
        const int GapsAt = 21;
        if (frame.Length < at + GapsAt + 3 || !(frame[at..].StartsWith("LAME"u8) || frame[at..].StartsWith("Lav"u8)))
            return new MpegInfoFrame(frames, bytes, null, 0);
        ReadOnlySpan<byte> gaps = frame.Slice(at + GapsAt, 3);
        return new MpegInfoFrame(frames, bytes, gaps[0] << 4 | gaps[1] >> 4, (gaps[1] & 15) << 8 | gaps[2]);

        uint Take(ReadOnlySpan<byte> data, uint flag, int length)
        {
            if ((flags & flag) == 0 || data.Length < at + length)
                return 0;
            at += length;
            return BinaryPrimitives.ReadUInt32BigEndian(data[(at - length)..]);
        }
    }

    private static int SideLength(in MpegHeader header) =>
        header.IsFirstVersion ? (header.IsMono ? 17 : 32) : (header.IsMono ? 9 : 17);
}
